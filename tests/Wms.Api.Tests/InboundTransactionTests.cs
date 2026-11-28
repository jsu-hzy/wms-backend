using System.Net;
using System.Net.Http.Json;

namespace Wms.Api.Tests;

/// <summary>
/// 事务边界的行为验证（B2）。
///
/// 这一组的价值不是"接口能返回 204"，而是回答一个更难的问题：
/// **库存已经写进去了，单据保存失败时，库存会不会退回去？**
///
/// 旧实现里两个上下文各自提交，答案是"不会"——货已经移到正式货位，
/// 单据却还停在待上架，重试时又因为"目标货位 == 当前货位"被拒，永久卡死。
/// 这里用"同一行并发上架"制造一个真实的保存冲突：
/// 两个请求读到同一行版本，一个成功、一个撞行版本失败，
/// 失败那个的库存移动必须随事务一起消失。
/// </summary>
public sealed class InboundTransactionTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";

    private static readonly string[] AllPermissions =
    [
        "masterdata.view",
        "masterdata.write",
        "inbound.view",
        "inbound.receive", "inbound.inspect", "inbound.putaway",
        "inventory.view"
    ];

    [Fact]
    public async Task 同一行并发上架只应移动一次库存()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        // 需检物料：质检要真的回写库存，免检物料没有待检余额会被拒
        var materialId = await CreateInspectableMaterialAsync(client);
        var warehouseId = await ResolveWarehouseIdAsync(client);
        var supplierId = await ResolveSupplierIdAsync(client);
        var targetLocationId = await ResolveStorageLocationIdAsync(client);

        const decimal quantity = 10m;

        var created = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo = UniqueCode("RC"),
            warehouseId,
            sourceType = 1,
            supplierId,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var receiptId = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var received = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "TX-B01"
        });
        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);

        var inspectStart = await client.PostAsync($"{ReceiptsPath}/{receiptId}/lines/1/inspect-start", null);
        Assert.Equal(HttpStatusCode.NoContent, inspectStart.StatusCode);

        var inspected = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = quantity,
            unqualifiedQuantity = 0m
        });
        // 质检返回 200 + 摘要
        Assert.Equal(HttpStatusCode.OK, inspected.StatusCode);

        var putawayUrl = $"{ReceiptsPath}/{receiptId}/lines/1/putaway?targetLocationId={targetLocationId}";

        // 两个请求同时上架同一行：正常情况下只有一个能提交成功，
        // 另一个要么被行版本拒绝、要么被幂等检查挡住
        var responses = await Task.WhenAll(
            client.PostAsync(putawayUrl, null),
            client.PostAsync(putawayUrl, null));

        // 期望恰好一个成功：另一个被行版本/幂等/状态校验挡下（422）。
        // 两个都失败说明校验太严，两个都成功说明并发保护失效 —— 都要报出来。
        var succeeded = responses.Count(r => r.StatusCode == HttpStatusCode.NoContent);

        Assert.True(
            succeeded == 1,
            $"预期恰好一个成功，实际 {succeeded} 个；"
            + string.Join(" | ", responses.Select(r => $"{(int)r.StatusCode}")));

        // 关键断言：库存在总账上只有 10，在目标货位上也只有 10。
        // 如果失败那个请求的库存移动没有回滚，这里会是 20（或暂存位出现负数）。
        var balances = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        Assert.Equal(quantity, balances!.Sum(b => b.OnHand));
        Assert.Equal(quantity, balances!.Where(b => b.LocationId == targetLocationId).Sum(b => b.OnHand));

        // 单据必须与库存一致：行已上架、单据已完成
        var detail = await client.GetFromJsonAsync<ReceiptDetail>($"{ReceiptsPath}/{receiptId}");

        Assert.Equal(6, detail!.Lines.Single().Status); // 6 = 已上架
        Assert.Equal(4, detail.Status);                 // 4 = 已完成
    }

    // ── 辅助（与 ApiWritePathSuccessTests 同口径，避免跨类共享私有方法） ──

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    private static async Task<long> CreateInspectableMaterialAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("MAT"),
            materialName = "事务回滚验证物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = false,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    private static async Task<long> ResolveWarehouseIdAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        return warehouses!.First(w => !w.IsVirtual).Id;
    }

    private static async Task<long> ResolveSupplierIdAsync(HttpClient client)
    {
        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");
        return partners!.First().Id;
    }

    /// <summary>
    /// 建一个专用上架货位（不限容量、允许混放）。
    /// 不能复用库里现成的货位：别的用例会建禁止混放/限容的货位，
    /// 一旦挑中它们，本用例会因为"不允许混放"而失败（实测踩到）。
    /// </summary>
    private static async Task<long> ResolveStorageLocationIdAsync(HttpClient client)
    {
        var zones = await client.GetFromJsonAsync<List<ZoneRow>>("/api/master-data/zones");
        var storageZone = zones!.First(z => z.ZoneType == 2 && z.IsActive);

        var response = await client.PostAsJsonAsync("/api/master-data/locations", new
        {
            locationCode = UniqueCode("LOC"),
            zoneId = storageZone.Id,
            maxCapacity = 0m,
            isMixAllowed = true,
            pickSequence = 0
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    private sealed record CreatedId(long Id);

    private sealed record ReceiptDetail(long Id, byte Status, IReadOnlyList<ReceiptLine> Lines);

    private sealed record ReceiptLine(int LineNumber, byte Status);

    private sealed record WarehouseRow(long Id, bool IsVirtual);

    private sealed record PartnerRow(long Id);

    private sealed record ZoneRow(long Id, byte ZoneType, bool IsActive);

    private sealed record LocationRow(long Id);

    private sealed record BalanceRow(long LocationId, decimal OnHand, decimal Allocated, decimal Available);
}
