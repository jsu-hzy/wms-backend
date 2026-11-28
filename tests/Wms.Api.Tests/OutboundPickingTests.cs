using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wms.Infrastructure.Persistence.Inventory;

namespace Wms.Api.Tests;

/// <summary>
/// 拣货按行扣减（B3-c / 缺陷 R01）。
///
/// 改造前 `IssueOutAsync` 只按「单号」匹配占用：一张要料单有多行时，
/// 先提交的任务会吃掉别的行的占用，表现出来就是**拣 A 料却扣了 B 料的库存**。
/// 界面看不出异常，只有对账或盘点才会发现两种物料一多一少。
///
/// 本用例故意**先提交第 2 行**的任务：旧实现下第 2 行的扣减会命中第 1 行的占用，
/// 断言必然失败；按行匹配后，两行各扣各的。
/// </summary>
public sealed class OutboundPickingTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";
    private const string RequisitionsPath = "/api/outbound/requisitions";
    private const string TasksPath = "/api/outbound/pick-tasks";

    private static readonly string[] AllPermissions =
    [
        "masterdata.view", "masterdata.write",
        "inbound.view", "inbound.receive",
        "outbound.pick.claim", "inventory.view"
    ];

    [Fact]
    public async Task 多行要料单_各行只扣自己的物料()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialA = await CreateStockedMaterialAsync(client, 20m);
        var materialB = await CreateStockedMaterialAsync(client, 15m);

        const decimal quantityA = 5m;
        const decimal quantityB = 4m;

        var beforeA = await OnHandAsync(client, materialA);
        var beforeB = await OnHandAsync(client, materialB);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[]
            {
                new { materialId = materialA, unitCode = "KG", requestedQuantity = quantityA },
                new { materialId = materialB, unitCode = "KG", requestedQuantity = quantityB }
            }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var tasks = await TasksOfAsync(client, requisitionNo);
        Assert.Equal(2, tasks.Count);

        var taskA = tasks.Single(x => x.MaterialId == materialA);
        var taskB = tasks.Single(x => x.MaterialId == materialB);

        // 关键顺序：先拣第 2 行（B）。旧实现下 B 的提交会占用 A 的分配记录。
        await PickAsync(client, taskB.Id, quantityB);
        await PickAsync(client, taskA.Id, quantityA);

        var afterA = await OnHandAsync(client, materialA);
        var afterB = await OnHandAsync(client, materialB);

        Assert.Equal(beforeA - quantityA, afterA);
        Assert.Equal(beforeB - quantityB, afterB);

        // 流水也要对得上：每种物料只有一条对应数量的 PickOut
        var movesA = await PickOutsAsync(materialA);
        var movesB = await PickOutsAsync(materialB);

        Assert.Contains(movesA, m => m == -quantityA);
        Assert.Contains(movesB, m => m == -quantityB);
        Assert.DoesNotContain(movesA, m => m == -quantityB);
        Assert.DoesNotContain(movesB, m => m == -quantityA);
    }

    [Fact]
    public async Task 重复提交拣货被拒_库存不再变化()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(client, 10m);
        const decimal quantity = 3m;

        var before = await OnHandAsync(client, materialId);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var task = (await TasksOfAsync(client, requisitionNo)).Single();
        await PickAsync(client, task.Id, quantity);

        var again = await client.PostAsync($"{TasksPath}/{task.Id}/submit", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        Assert.Equal(before - quantity, await OnHandAsync(client, materialId));
    }

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    /// <summary>建一个免检物料并一次性收货，保证有确定可分配量。</summary>
    private static async Task<long> CreateStockedMaterialAsync(HttpClient client, decimal quantity)
    {
        var material = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("PKMAT"),
            materialName = "拣货验证物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, material.StatusCode);
        var materialId = (await material.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");

        var receipt = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo = UniqueCode("RC"),
            warehouseId = await WarehouseIdAsync(client),
            sourceType = 1,
            supplierId = partners!.First().Id,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        var receiptId = (await receipt.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var received = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "PK-B01"
        });

        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);
        return materialId;
    }

    private static async Task<decimal> WarehouseIdAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        return warehouses!.First(x => !x.IsVirtual).Id;
    }

    private static async Task<List<TaskRow>> TasksOfAsync(HttpClient client, string requisitionNo)
    {
        var tasks = await client.GetFromJsonAsync<List<TaskRow>>($"{TasksPath}?take=200");
        return tasks!.Where(x => x.RequisitionNo == requisitionNo).ToList();
    }

    private static async Task PickAsync(HttpClient client, long taskId, decimal quantity)
    {
        foreach (var step in new[]
        {
            $"{TasksPath}/{taskId}/claim?operatorId=1",
            $"{TasksPath}/{taskId}/start",
            $"{TasksPath}/{taskId}/scan?quantity={quantity}",
            $"{TasksPath}/{taskId}/submit"
        })
        {
            var response = await client.PostAsync(step, null);
            Assert.True(response.IsSuccessStatusCode, $"{step} -> {(int)response.StatusCode}");
        }
    }

    private static async Task<decimal> OnHandAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        return rows!.Sum(x => x.OnHand);
    }

    /// <summary>直接读流水：验证"扣的是哪种物料、扣了多少"，接口层没有原始流水列表。</summary>
    private async Task<List<decimal>> PickOutsAsync(long materialId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        return await db.Transactions
            .AsNoTracking()
            .Where(x => x.MaterialId == materialId && (byte)x.MoveType == 4)   // 4 = PickOut
            .Select(x => x.QuantityDelta)
            .ToListAsync();
    }

    // ── 只读形状 ──────────────────────────────────────

    private sealed record CreatedId(long Id);

    private sealed record TaskRow(long Id, string RequisitionNo, long MaterialId);

    private sealed record BalanceRow(decimal OnHand);

    private sealed record WarehouseRow(long Id, long WarehouseId, bool IsVirtual);

    private sealed record PartnerRow(long Id);
}
