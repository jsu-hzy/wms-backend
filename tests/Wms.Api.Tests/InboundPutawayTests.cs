using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wms.Infrastructure.Persistence.Inbound;

namespace Wms.Api.Tests;

/// <summary>
/// 上架（B3-b / 缺陷 R04 上架侧、R02 校验顺序）。
///
/// 改造前：上架数量取「实收 − 拒收」，部分合格 8/2 的货会把 2 件不合格品
/// 一起搬进正式货位；目标货位不校验库区类型、容量、混放。
///
/// 现在：上架数量 = 合格量；目标必须是存储区/拣货区，且满足容量与混放规则，
/// 校验全部排在库存变动之前（失败时库存一分不动）。
/// </summary>
public sealed class InboundPutawayTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";
    private const string LocationsPath = "/api/master-data/locations";

    private const byte StatusAvailable = 1;
    private const byte StatusInspection = 2;

    private sealed record PutawayResult(string TaskNo, long FromLocationId, long ToLocationId, decimal Quantity);

    private static readonly string[] AllPermissions =
    [
        "masterdata.view", "masterdata.write",
        "inbound.view", "inbound.receive", "inbound.inspect", "inbound.putaway",
        "outbound.pick.claim", "inventory.view"
    ];

    [Fact]
    public async Task 部分合格_只上架合格量_暂存位该标签清零()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client);
        var receiptId = await CreateReceiptAsync(client, materialId, 10m);
        await ReceiveAsync(client, receiptId, 10m);
        await InspectAsync(client, receiptId, 8m, 2m);

        var target = await CreateLocationAsync(client, maxCapacity: 0m, isMixAllowed: true);

        var putaway = await client.PostAsync(
            $"{ReceiptsPath}/{receiptId}/lines/1/putaway?targetLocationId={target}",
            null);

        Assert.Equal(HttpStatusCode.OK, putaway.StatusCode);

        var result = await putaway.Content.ReadFromJsonAsync<PutawayResult>();
        Assert.NotNull(result);
        Assert.StartsWith("PA-", result.TaskNo);
        Assert.NotEqual(target, result.FromLocationId);
        Assert.Equal(target, result.ToLocationId);
        Assert.Equal(8m, result.Quantity);

        // 推荐货位必须在生成任务时固化，不能等到扫码再算（否则结果会随库存漂移）
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InboundDbContext>();
        var task = await db.PutawayTasks.AsNoTracking().SingleAsync(x => x.TaskNo == result.TaskNo);
        Assert.NotNull(task.RecommendedLocationId);
        Assert.NotEqual(result.FromLocationId, task.RecommendedLocationId.Value);

        var balances = await BalancesAsync(client, materialId);

        // 只上架 8（合格量），不是 10（实收）
        Assert.Equal(8m, balances.Where(x => x.LocationId == target && x.Status == StatusAvailable)
            .Sum(x => x.OnHand));

        // 暂存位不能再留下可用或待检的该标签余额
        Assert.Equal(0m, balances.Where(x => x.LocationId != target).Sum(x => x.OnHand));

        // 单据完成
        var detail = await client.GetFromJsonAsync<ReceiptDetail>($"{ReceiptsPath}/{receiptId}");
        Assert.Equal(4, detail!.Status);
    }

    [Fact]
    public async Task 未质检上架被拒_且库存一分不动()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client);
        var receiptId = await CreateReceiptAsync(client, materialId, 6m);
        await ReceiveAsync(client, receiptId, 6m);

        var target = await CreateLocationAsync(client, maxCapacity: 0m, isMixAllowed: true);

        var putaway = await client.PostAsync(
            $"{ReceiptsPath}/{receiptId}/lines/1/putaway?targetLocationId={target}",
            null);

        // 422 且库存仍在待检：校验发生在库存写入之前（R02）
        Assert.Equal(HttpStatusCode.UnprocessableEntity, putaway.StatusCode);

        var balances = await BalancesAsync(client, materialId);
        Assert.Equal(6m, balances.Sum(x => x.OnHand));
        Assert.Equal(6m, balances.Where(x => x.Status == StatusInspection).Sum(x => x.OnHand));
        Assert.Equal(0m, balances.Where(x => x.LocationId == target).Sum(x => x.OnHand));
    }

    [Fact]
    public async Task 目标货位容量不足或禁止混放_均被拒()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        // ── 容量不足：上限 5，上架 8
        var materialA = await CreateMaterialAsync(client);
        var receiptA = await CreateReceiptAsync(client, materialA, 8m);
        await ReceiveAsync(client, receiptA, 8m);
        await InspectAsync(client, receiptA, 8m, 0m);

        var small = await CreateLocationAsync(client, maxCapacity: 5m, isMixAllowed: true);

        var overflow = await client.PostAsync(
            $"{ReceiptsPath}/{receiptA}/lines/1/putaway?targetLocationId={small}",
            null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, overflow.StatusCode);

        // ── 禁止混放：货位先放进 A，再放 B 必须被拒
        var single = await CreateLocationAsync(client, maxCapacity: 0m, isMixAllowed: false);

        var firstPutaway = await client.PostAsync(
            $"{ReceiptsPath}/{receiptA}/lines/1/putaway?targetLocationId={single}",
            null);

        Assert.Equal(HttpStatusCode.OK, firstPutaway.StatusCode);

        var materialB = await CreateMaterialAsync(client);
        var receiptB = await CreateReceiptAsync(client, materialB, 2m);
        await ReceiveAsync(client, receiptB, 2m);
        await InspectAsync(client, receiptB, 2m, 0m);

        var mixed = await client.PostAsync(
            $"{ReceiptsPath}/{receiptB}/lines/1/putaway?targetLocationId={single}",
            null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, mixed.StatusCode);

        // B 的货仍在暂存位，没有被挪走
        var balancesB = await BalancesAsync(client, materialB);
        Assert.Equal(2m, balancesB.Where(x => x.LocationId != single).Sum(x => x.OnHand));
    }

    [Fact]
    public async Task 重复上架返回第一次结果_且不产生第二次移动()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client);
        var receiptId = await CreateReceiptAsync(client, materialId, 4m);
        await ReceiveAsync(client, receiptId, 4m);
        await InspectAsync(client, receiptId, 4m, 0m);

        var target = await CreateLocationAsync(client, maxCapacity: 0m, isMixAllowed: true);
        var url = $"{ReceiptsPath}/{receiptId}/lines/1/putaway?targetLocationId={target}";

        var first = await client.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var again = await client.PostAsync(url, null);

        // 幂等键命中：同键重复请求返回第一次的结果，不再移动库存
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var firstResult = await first.Content.ReadFromJsonAsync<PutawayResult>();
        var againResult = await again.Content.ReadFromJsonAsync<PutawayResult>();
        Assert.Equal(firstResult!.TaskNo, againResult!.TaskNo);
        Assert.Equal(firstResult.Quantity, againResult.Quantity);

        var balances = await BalancesAsync(client, materialId);
        Assert.Equal(4m, balances.Sum(x => x.OnHand));
    }

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    private static async Task<long> CreateMaterialAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("PAMAT"),
            materialName = "上架验证物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = false,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    /// <summary>在存储区下建一个新货位，避免和其它用例抢同一个位置。</summary>
    private static async Task<long> CreateLocationAsync(
        HttpClient client,
        decimal maxCapacity,
        bool isMixAllowed)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        var warehouseId = warehouses!.First(x => !x.IsVirtual).Id;

        var zones = await client.GetFromJsonAsync<List<ZoneRow>>(
            $"/api/master-data/zones?warehouseId={warehouseId}");

        var storageZone = zones!.First(x => x.ZoneType == 2 && x.IsActive);

        var response = await client.PostAsJsonAsync(LocationsPath, new
        {
            locationCode = UniqueCode("PA-LOC"),
            zoneId = storageZone.Id,
            maxCapacity,
            isMixAllowed,
            pickSequence = 0
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    private static async Task<long> CreateReceiptAsync(HttpClient client, long materialId, decimal quantity)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        var warehouseId = warehouses!.First(x => !x.IsVirtual).Id;

        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");

        var response = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo = UniqueCode("RC"),
            warehouseId,
            sourceType = 1,
            supplierId = partners!.First().Id,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    private static async Task ReceiveAsync(HttpClient client, long receiptId, decimal quantity)
    {
        var response = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "PA-B01"
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task InspectAsync(HttpClient client, long receiptId, decimal qualified, decimal unqualified)
    {
        var start = await client.PostAsync($"{ReceiptsPath}/{receiptId}/lines/1/inspect-start", null);
        Assert.Equal(HttpStatusCode.NoContent, start.StatusCode);

        var response = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = qualified,
            unqualifiedQuantity = unqualified
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<List<BalanceRow>> BalancesAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");
        return rows!;
    }

    // ── 只读形状 ──────────────────────────────────────

    private sealed record CreatedId(long Id);

    private sealed record BalanceRow(long LocationId, byte Status, decimal OnHand);

    private sealed record ReceiptDetail(long Id, byte Status);

    private sealed record WarehouseRow(long Id, bool IsVirtual);

    private sealed record ZoneRow(long Id, byte ZoneType, bool IsActive);

    private sealed record PartnerRow(long Id);
}
