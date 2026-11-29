using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wms.Application.Inventory;
using Wms.Contracts.Inventory;
using Wms.Infrastructure.Persistence.Inbound;
using Wms.Infrastructure.Persistence.Inventory;

namespace Wms.Api.Tests;

/// <summary>
/// 质检回写库存（B3-a / 缺陷 R03、R04 的库存侧）。
///
/// 这组用例是本轮的核心证据：改造前「非免检物料收货后余额永远停在待检、
/// 永远不可分配」，而现有用例全用免检物料，所以这个断点从未被暴露。
/// 这里用的每个物料都是 isInspectionExempt = false。
///
/// 断言口径：
/// 1. 余额状态（可用 / 待检）—— 证明库存真的动了，不是只改了单据；
/// 2. 流水类型与条数 —— 证明每次余额变动都有账可查（对账能算出 0）；
/// 3. 拒收单 —— 证明不合格品有凭证，而不是"账上消失了"。
/// </summary>
public sealed class InboundInspectionTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";

    private const byte StatusAvailable = 1;
    private const byte StatusInspection = 2;
    private const byte StatusFrozen = 3;

    private static readonly string[] AllPermissions =
    [
        "masterdata.view", "masterdata.write",
        "inbound.view", "inbound.receive", "inbound.inspect", "inbound.concession", "inbound.putaway",
        "outbound.pick.claim", "inventory.view"
    ];

    [Fact]
    public async Task 部分合格_合格量转可用_不合格量扣减并生成拒收单()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var receiptId = await CreateReceiptAsync(client, materialId, 10m);
        await ReceiveAsync(client, receiptId, 10m);

        var start = await client.PostAsync($"{ReceiptsPath}/{receiptId}/lines/1/inspect-start", null);
        Assert.Equal(HttpStatusCode.NoContent, start.StatusCode);

        var inspected = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = 8m,
            unqualifiedQuantity = 2m,
            rejectReason = "来料破损"
        });

        // 200 + 摘要：质检结果必须当场可见
        Assert.Equal(HttpStatusCode.OK, inspected.StatusCode);
        var summary = await inspected.Content.ReadFromJsonAsync<InspectionSummary>();
        Assert.NotNull(summary);
        Assert.Equal(8m, summary!.QualifiedQuantity);
        Assert.Equal(2m, summary.UnqualifiedQuantity);
        Assert.False(string.IsNullOrWhiteSpace(summary.RejectNo), "不合格量必须生成拒收单号");

        // 断言 1：待检 10 → 可用 8、待检 0
        var balances = await BalancesAsync(client, materialId);
        Assert.Equal(8m, balances.Where(x => x.Status == StatusAvailable).Sum(x => x.OnHand));
        Assert.Equal(0m, balances.Where(x => x.Status == StatusInspection).Sum(x => x.OnHand));

        // 断言 2：流水 = 2 条 InspectionPass（-8/+8）+ 1 条 RejectOut（-2）
        var moves = await MovesAsync(materialId);
        Assert.Equal(2, moves.Count(x => x.MoveType == 3));                    // InspectionPass
        Assert.Equal(1, moves.Count(x => x.MoveType == 7 && x.Delta == -2m));  // RejectOut

        // 断言 3：拒收单数量与原因对得上
        var rejections = await client.GetFromJsonAsync<List<RejectRow>>("/api/inbound/rejections?take=50");
        var reject = Assert.Single(rejections!, x => x.RejectNo == summary.RejectNo);
        Assert.Equal(2m, reject.RejectQuantity);
        Assert.Equal("来料破损", reject.RejectReason);
        Assert.Equal(1, reject.Status);   // 1 = 新建，等处置

        // 断言 4：对账仍为 0
        var reconcile = await client.GetFromJsonAsync<ReconcileRow>("/api/inventory/reconcile");
        Assert.Equal(0, reconcile!.MismatchCount);
    }

    [Fact]
    public async Task 质检合格量决定可分配量()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var receiptId = await CreateReceiptAsync(client, materialId, 10m);
        await ReceiveAsync(client, receiptId, 10m);

        // 质检前：待检余额不参与分配，要 1 也该被拒
        var beforeInspect = await CreateRequisitionAsync(client, materialId, 1m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, beforeInspect.StatusCode);

        await InspectAsync(client, receiptId, 8m, 2m);

        // 要 9（超过合格量 8）→ 422；要 8 → 201
        var tooMany = await CreateRequisitionAsync(client, materialId, 9m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMany.StatusCode);

        var ok = await CreateRequisitionAsync(client, materialId, 8m);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task 全不合格_余额清零_拒收单可处置且不能重复处置()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var receiptId = await CreateReceiptAsync(client, materialId, 5m);
        await ReceiveAsync(client, receiptId, 5m);
        await InspectAsync(client, receiptId, 0m, 5m);

        var balances = await BalancesAsync(client, materialId);
        Assert.All(balances, row => Assert.Equal(0m, row.OnHand));

        var rejections = await client.GetFromJsonAsync<List<RejectRow>>("/api/inbound/rejections?take=50");
        var reject = rejections!.First(x => x.RejectQuantity == 5m);

        var handled = await client.PostAsJsonAsync(
            $"/api/inbound/rejections/{reject.Id}/handle",
            new { target = 3 });   // 3 = 报废

        Assert.Equal(HttpStatusCode.NoContent, handled.StatusCode);

        var again = await client.PostAsJsonAsync(
            $"/api/inbound/rejections/{reject.Id}/handle",
            new { target = 3 });

        // 重复处置必须拒绝：库存已在质检时扣过，再处理一次就是重复扣减
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);

        var after = (await client.GetFromJsonAsync<List<RejectRow>>("/api/inbound/rejections?take=50"))!
            .First(x => x.Id == reject.Id);

        Assert.Equal(3, after.Status);
        Assert.NotNull(after.HandledAt);
    }

    [Fact]
    public async Task 质检数量不等_免检物料被拒_重复提交复用结果()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        // ── 合格 + 不合格 ≠ 待检
        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var receiptId = await CreateReceiptAsync(client, materialId, 10m);
        await ReceiveAsync(client, receiptId, 10m);

        var start = await client.PostAsync($"{ReceiptsPath}/{receiptId}/lines/1/inspect-start", null);
        Assert.Equal(HttpStatusCode.NoContent, start.StatusCode);

        var mismatch = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = 8m,
            unqualifiedQuantity = 1m
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);

        // ── 正常出结果后再提交一次
        var ok = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = 10m,
            unqualifiedQuantity = 0m
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var okSummary = await ok.Content.ReadFromJsonAsync<InspectionSummary>();

        var repeat = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = 10m,
            unqualifiedQuantity = 0m
        });

        // 幂等键命中：返回第一次的质检单号，不重复回写库存
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var repeatSummary = await repeat.Content.ReadFromJsonAsync<InspectionSummary>();
        Assert.Equal(okSummary!.InspectionNo, repeatSummary!.InspectionNo);

        // ── 免检物料调质检：没有待检余额，必须拒绝
        var exemptMaterialId = await CreateMaterialAsync(client, inspectionExempt: true);
        var exemptReceiptId = await CreateReceiptAsync(client, exemptMaterialId, 3m);
        await ReceiveAsync(client, exemptReceiptId, 3m);

        var exemptStart = await client.PostAsync(
            $"{ReceiptsPath}/{exemptReceiptId}/lines/1/inspect-start", null);

        Assert.Equal(HttpStatusCode.NoContent, exemptStart.StatusCode);

        var exemptInspect = await client.PostAsJsonAsync($"{ReceiptsPath}/{exemptReceiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = 3m,
            unqualifiedQuantity = 0m
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, exemptInspect.StatusCode);
    }

    [Fact]
    public async Task 让步接收_回补不合格量并留审批人()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);
        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var (receiptId, rejectId) = await CreateFullyRejectedAsync(client, materialId);

        var before = await BalancesAsync(client, materialId);
        Assert.Equal(0m, before.Sum(x => x.OnHand));

        var response = await client.PostAsJsonAsync(
            $"{ReceiptsPath}/{receiptId}/rejections/{rejectId}/concession",
            new { remark = "生产急需" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ConcessionResult>();
        Assert.NotNull(result);
        Assert.Equal("api-test-user", result!.ApprovedBy);
        Assert.Equal(10m, result.Quantity);

        var rejections = await client.GetFromJsonAsync<List<RejectRow>>("/api/inbound/rejections?take=50");
        Assert.Equal(4, Assert.Single(rejections!, x => x.Id == rejectId).Status);

        var after = await BalancesAsync(client, materialId);
        Assert.Equal(10m, after.Sum(x => x.OnHand));
        Assert.Equal(10m, after.Where(x => x.Status == StatusAvailable).Sum(x => x.OnHand));

        var reconcile = await client.GetFromJsonAsync<ReconcileRow>("/api/inventory/reconcile");
        Assert.Equal(0, reconcile!.MismatchCount);
    }

    [Fact]
    public async Task 无让步接收权限_调让步接口返回403且不回补库存()
    {
        var client = factory.CreateClientWithPermissions(
            "masterdata.view", "masterdata.write",
            "inbound.view", "inbound.receive", "inbound.inspect",
            "inventory.view");

        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var (receiptId, rejectId) = await CreateFullyRejectedAsync(client, materialId);

        var response = await client.PostAsJsonAsync(
            $"{ReceiptsPath}/{receiptId}/rejections/{rejectId}/concession",
            new { remark = "越权审批" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var balances = await BalancesAsync(client, materialId);
        Assert.Equal(0m, balances.Sum(x => x.OnHand));
    }

    [Fact]
    public async Task 库存状态迁移_冻结与解冻只改状态不改总量()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var receiptId = await CreateReceiptAsync(client, materialId, 10m);
        await ReceiveAsync(client, receiptId, 10m);
        await InspectAsync(client, receiptId, 10m, 0m);

        var receipt = await client.GetFromJsonAsync<ReceiptWithNoRow>($"{ReceiptsPath}/{receiptId}");
        var labelCode = $"{receipt!.ReceiptNo}-1";

        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<IInboundStockWriter>();

        await writer.FreezeAsync(new StockStatusRequest(labelCode, 4m, "TEST-FREEZE"), CancellationToken.None);

        var frozen = await BalancesAsync(client, materialId);
        Assert.Equal(6m, frozen.Where(x => x.Status == StatusAvailable).Sum(x => x.OnHand));
        Assert.Equal(4m, frozen.Where(x => x.Status == StatusFrozen).Sum(x => x.OnHand));

        await writer.UnfreezeAsync(new StockStatusRequest(labelCode, 4m, "TEST-UNFREEZE"), CancellationToken.None);

        var unfrozen = await BalancesAsync(client, materialId);
        Assert.Equal(10m, unfrozen.Where(x => x.Status == StatusAvailable).Sum(x => x.OnHand));
        Assert.Equal(0m, unfrozen.Where(x => x.Status == StatusFrozen).Sum(x => x.OnHand));

        var reconcile = await client.GetFromJsonAsync<ReconcileRow>("/api/inventory/reconcile");
        Assert.Equal(0, reconcile!.MismatchCount);
    }

    [Fact]
    public async Task 拒收转冻结_回补冻结库存并记录创建人()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);
        var materialId = await CreateMaterialAsync(client, inspectionExempt: false);
        var (_, rejectId) = await CreateFullyRejectedAsync(client, materialId);

        var before = await BalancesAsync(client, materialId);
        Assert.Equal(0m, before.Sum(x => x.OnHand));

        var response = await client.PostAsync($"/api/inbound/rejections/{rejectId}/freeze", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var after = await BalancesAsync(client, materialId);
        Assert.Equal(10m, after.Where(x => x.Status == StatusFrozen).Sum(x => x.OnHand));

        var rejections = await client.GetFromJsonAsync<List<RejectRow>>("/api/inbound/rejections?take=50");
        Assert.Equal(5, Assert.Single(rejections!, x => x.Id == rejectId).Status);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InboundDbContext>();
        var createdBy = await db.RejectOrders.AsNoTracking()
            .Where(x => x.Id == rejectId)
            .Select(x => x.CreatedBy)
            .SingleAsync();
        Assert.Equal("api-test-user", createdBy);
    }

    [Fact]
    public async Task 收货单号留空时由服务端按规则生成()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);
        var materialId = await CreateMaterialAsync(client, inspectionExempt: true);

        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");

        var response = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            warehouseId = warehouses!.First(x => !x.IsVirtual).Id,
            sourceType = 1,
            supplierId = partners!.First().Id,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = 3m } }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var detail = await client.GetFromJsonAsync<ReceiptWithNoRow>($"{ReceiptsPath}/{id}");
        Assert.StartsWith("RC", detail!.ReceiptNo);
        Assert.True(detail.ReceiptNo.Length > 8);
    }

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    private static async Task<(long ReceiptId, long RejectId)> CreateFullyRejectedAsync(
        HttpClient client,
        long materialId)
    {
        var receiptId = await CreateReceiptAsync(client, materialId, 10m);
        await ReceiveAsync(client, receiptId, 10m);

        var start = await client.PostAsync($"{ReceiptsPath}/{receiptId}/lines/1/inspect-start", null);
        Assert.Equal(HttpStatusCode.NoContent, start.StatusCode);

        var inspect = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = 0m,
            unqualifiedQuantity = 10m,
            rejectReason = "让步接收测试"
        });
        Assert.Equal(HttpStatusCode.OK, inspect.StatusCode);

        var summary = await inspect.Content.ReadFromJsonAsync<InspectionSummary>();
        Assert.False(string.IsNullOrWhiteSpace(summary!.RejectNo));

        var rejections = await client.GetFromJsonAsync<List<RejectRow>>("/api/inbound/rejections?take=50");
        var reject = Assert.Single(rejections!, x => x.RejectNo == summary.RejectNo);
        return (receiptId, reject.Id);
    }

    private static async Task<long> CreateMaterialAsync(HttpClient client, bool inspectionExempt)
    {
        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("QCMAT"),
            materialName = inspectionExempt ? "免检物料" : "需检物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = inspectionExempt,
            safetyStock = 0m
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
            batchNo = "QC-B01"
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

    private static async Task<HttpResponseMessage> CreateRequisitionAsync(
        HttpClient client,
        long materialId,
        decimal quantity)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");

        return await client.PostAsJsonAsync("/api/outbound/requisitions", new
        {
            requisitionNo = UniqueCode("REQ"),
            warehouseId = warehouses!.First(x => !x.IsVirtual).Id,
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = quantity } }
        });
    }

    private static async Task<List<BalanceRow>> BalancesAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");
        return rows!;
    }

    /// <summary>直接读流水表：验收要求「流水类型与条数」，接口层没有原始流水列表。</summary>
    private async Task<List<MoveRow>> MovesAsync(long materialId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        return await db.Transactions
            .AsNoTracking()
            .Where(x => x.MaterialId == materialId)
            .Select(x => new MoveRow((byte)x.MoveType, x.QuantityDelta))
            .ToListAsync();
    }

    // ── 只读形状 ──────────────────────────────────────

    private sealed record CreatedId(long Id);

    private sealed record ReceiptWithNoRow(long Id, string ReceiptNo);

    private sealed record ConcessionResult(
        string RejectNo,
        string InspectionNo,
        string ApprovedBy,
        decimal Quantity);

    private sealed record InspectionSummary(
        string InspectionNo,
        decimal InspectedQuantity,
        decimal QualifiedQuantity,
        decimal UnqualifiedQuantity,
        byte Result,
        string? RejectNo);

    private sealed record RejectRow(
        long Id,
        string RejectNo,
        decimal RejectQuantity,
        string RejectReason,
        byte Status,
        DateTime? HandledAt);

    private sealed record BalanceRow(byte Status, decimal OnHand);

    private sealed record MoveRow(byte MoveType, decimal Delta);

    private sealed record WarehouseRow(long Id, bool IsVirtual);

    private sealed record PartnerRow(long Id);

    private sealed record ReconcileRow(int MismatchCount);
}
