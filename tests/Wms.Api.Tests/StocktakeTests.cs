using System.Net;
using System.Net.Http.Json;

namespace Wms.Api.Tests;

/// <summary>
/// 盘点域的两处越权/泄露（B3-f / 缺陷 R06、R17）。
///
/// 1. 裸过账接口 `/api/inventory/stocktake/post` 能绕过盘点单直接改库存，
///    且 `/api/inventory` 的写操作没有权限点 —— 谁拿到 token 都能凭空调库存。
///    本批直接删除该端点（统一走 plans/{id}/post）。
/// 2. 盲盘只在前端隐藏账面数：接口照常返回 `bookQuantity`，
///    打开开发者工具就能看到，盲盘形同虚设。改为服务端脱敏。
/// </summary>
public sealed class StocktakeTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private static readonly string[] AllPermissions =
    [
        "masterdata.view", "masterdata.write",
        "inbound.view", "inbound.receive", "inbound.inspect", "inbound.putaway",
        "outbound.pick.claim", "outbound.pick.submit", "inventory.view",
        "inventory.adjust"
    ];

    [Fact]
    public async Task 裸过账接口已移除()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var response = await client.PostAsJsonAsync("/api/inventory/stocktake/post", new
        {
            sourceNo = "ZZ-RAW-POST",
            lines = new[] { new { balanceId = 1, countedQuantity = 999m } }
        });

        // 404：路由不存在。保留这个口子等于留了一条不经过盘点单、不写审计的改库存通道
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task 盲盘详情不返回账面数与差异_非盲盘照常返回()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var zone = await FirstStockedZoneAsync(client);
        var warehouseId = await WarehouseIdAsync(client);
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

        var blindPlan = await CreatePlanAsync(client, "ZZ-BLIND", warehouseId, zone.Id, today, blindCount: true);
        var blind = await client.GetFromJsonAsync<PlanDetail>($"/api/inventory/stocktake/plans/{blindPlan}");

        Assert.NotEmpty(blind!.Tasks.SelectMany(x => x.Lines));
        Assert.All(blind.Tasks.SelectMany(x => x.Lines), line =>
        {
            Assert.Null(line.BookQuantity);
            Assert.Null(line.VarianceQuantity);
        });

        // 非盲盘不受影响：照常给出快照值（否则这条脱敏会把正常业务也一起遮掉）
        var openPlan = await CreatePlanAsync(client, "ZZ-OPEN", warehouseId, zone.Id, today, blindCount: false);
        var open = await client.GetFromJsonAsync<PlanDetail>($"/api/inventory/stocktake/plans/{openPlan}");

        Assert.All(open!.Tasks.SelectMany(x => x.Lines), line =>
            Assert.NotNull(line.BookQuantity));
    }

    [Fact]
    public async Task 盘点后发生的出库_过账时不被抹平()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        // 1) 造 10 件货（收货区），并记住它所在的库区与余额
        var materialId = await CreateStockedMaterialAsync(client, 10m);
        var balance = (await BalancesAsync(client, materialId)).Single();

        // 2) 对该库区建盘点计划（快照 10）
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        var planId = await CreatePlanAsync(client, "ZZ-BASE", balance.WarehouseId, balance.ZoneId, today, false);

        var plan = await client.GetFromJsonAsync<PlanDetail>($"/api/inventory/stocktake/plans/{planId}");
        var line = plan!.Tasks.SelectMany(x => x.Lines).Single(x => x.MaterialId == materialId);
        Assert.Equal(10m, line.BookQuantity);

        var started = await client.PostAsync($"/api/inventory/stocktake/plans/{planId}/start", null);
        Assert.Equal(HttpStatusCode.NoContent, started.StatusCode);

        // 3) 逐行录实盘：本物料盘出 8 件（真差 2），其余行按账面数录（差异 0）。
        //    领域规则要求"全部行都录了才能完成"，所以不能只录这一行。
        foreach (var item in plan.Tasks.SelectMany(x => x.Lines))
        {
            var countedQuantity = item.MaterialId == materialId ? 8m : item.BookQuantity!.Value;

            var recorded = await client.PostAsJsonAsync(
                $"/api/inventory/stocktake/plans/{planId}/count",
                new { lineId = item.Id, countedQuantity });

            Assert.True(
                recorded.StatusCode == HttpStatusCode.NoContent,
                $"录实盘失败（行 {item.Id}）：{await recorded.Content.ReadAsStringAsync()}");
        }

        // 时间戳精度到毫秒：先停一下，确保出库流水落在"录入实盘"之后
        await Task.Delay(300);

        // 4) 盘完之后还有出库 3 件（真实业务，不能被当成盘点差异）
        var requisitionNo = UniqueCode("REQ");
        var requisition = await client.PostAsJsonAsync("/api/outbound/requisitions", new
        {
            requisitionNo,
            warehouseId = balance.WarehouseId,
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 3m } }
        });

        Assert.Equal(HttpStatusCode.Created, requisition.StatusCode);

        var tasks = await client.GetFromJsonAsync<List<PickTaskRow>>("/api/outbound/pick-tasks?take=200");
        var pickTask = tasks!.Single(x => x.RequisitionNo == requisitionNo);

        await client.PostAsync($"/api/outbound/pick-tasks/{pickTask.Id}/claim?operatorId=1", null);
        await client.PostAsync($"/api/outbound/pick-tasks/{pickTask.Id}/start", null);
        await client.PostAsync($"/api/outbound/pick-tasks/{pickTask.Id}/scan?quantity=3", null);

        var submitted = await client.PostAsync($"/api/outbound/pick-tasks/{pickTask.Id}/submit", null);
        Assert.Equal(HttpStatusCode.NoContent, submitted.StatusCode);

        Assert.Equal(7m, (await BalancesAsync(client, materialId)).Sum(x => x.OnHand));

        // 5) 过账：差异只有 2，不是"实盘 8 − 当前 7 = +1"
        var posted = await client.PostAsync($"/api/inventory/stocktake/plans/{planId}/post", null);
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync());

        // 最终 8 − 3 = 5：盘出的 2 件差异被修正，盘后的出库被保留
        Assert.Equal(5m, (await BalancesAsync(client, materialId)).Sum(x => x.OnHand));
    }

    [Fact]
    public async Task 无库存调整权限_盘点写接口返回403()
    {
        // 只有查看权限：能看到库存，但不能建计划/过账
        var client = factory.CreateClientWithPermissions("inventory.view", "masterdata.view");
        var zone = await FirstStockedZoneAsync(client);
        var warehouseId = await WarehouseIdAsync(client);

        var response = await client.PostAsJsonAsync("/api/inventory/stocktake/plans", new
        {
            planNo = UniqueCode("ZZ-DENY"),
            warehouseId,
            zoneId = zone.Id,
            plannedDate = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"),
            stocktakeMode = 2,
            blindCount = false
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task 并发建同号计划_不会返回500()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var zone = await FirstStockedZoneAsync(client);
        var warehouseId = await WarehouseIdAsync(client);
        var planNo = UniqueCode("ZZ-RACE");
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

        var body = new
        {
            planNo,
            planName = "并发建计划",
            warehouseId,
            zoneId = zone.Id,
            plannedDate = today,
            stocktakeMode = 2,
            blindCount = false
        };

        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/api/inventory/stocktake/plans", body),
            client.PostAsJsonAsync("/api/inventory/stocktake/plans", body));

        var codes = responses.Select(r => (int)r.StatusCode).ToArray();

        // 唯一索引撞车属于并发冲突，应该是 409（或先被预检拦成 422），绝不能是 500
        Assert.DoesNotContain(500, codes);
        Assert.Equal(1, codes.Count(code => code == 201));
    }

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..10]}";

    private static async Task<long> WarehouseIdAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        return warehouses!.First(x => !x.IsVirtual).Id;
    }

    private static async Task<List<BalanceRow>> BalancesAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        return rows!.Where(x => x.OnHand > 0m).ToList();
    }

    /// <summary>建一个免检物料并收货，保证有确定的账面量。</summary>
    private static async Task<long> CreateStockedMaterialAsync(HttpClient client, decimal quantity)
    {
        var material = await client.PostAsJsonAsync("/api/master-data/materials", new
        {
            materialCode = UniqueCode("STMAT"),
            materialName = "盘点基准验证物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, material.StatusCode);
        var materialId = (await material.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");

        var receipt = await client.PostAsJsonAsync("/api/inbound/receipts", new
        {
            receiptNo = UniqueCode("RC"),
            warehouseId = await WarehouseIdAsync(client),
            sourceType = 1,
            supplierId = partners!.First().Id,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        var receiptId = (await receipt.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var received = await client.PostAsJsonAsync($"/api/inbound/receipts/{receiptId}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "ST-B01"
        });

        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);
        return materialId;
    }

    /// <summary>挑一个有库存的存储区（空库区建计划会被 422 拒掉）。</summary>
    private static async Task<ZoneRow> FirstStockedZoneAsync(HttpClient client)
    {
        var balances = await client.GetFromJsonAsync<List<StockRow>>(
            "/api/inventory/balances?warehouseId=1&take=1000");

        var stockZoneId = balances!
            .Where(x => x.OnHand > 0m)
            .Select(x => x.ZoneId)
            .FirstOrDefault();

        var zones = await client.GetFromJsonAsync<List<ZoneRow>>("/api/master-data/zones");
        return zones!.First(x => x.Id == stockZoneId);
    }

    private static async Task<long> CreatePlanAsync(
        HttpClient client,
        string planNoPrefix,
        long warehouseId,
        long zoneId,
        string plannedDate,
        bool blindCount)
    {
        var response = await client.PostAsJsonAsync("/api/inventory/stocktake/plans", new
        {
            planNo = UniqueCode(planNoPrefix),
            planName = blindCount ? "盲盘验证" : "明盘验证",
            warehouseId,
            zoneId,
            plannedDate,
            stocktakeMode = 2,   // 2 = 动态
            blindCount
        });

        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"建计划失败：{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    // ── 只读形状 ──────────────────────────────────────

    private sealed record CreatedId(long Id);

    private sealed record WarehouseRow(long Id, bool IsVirtual);

    private sealed record ZoneRow(long Id, string ZoneCode);

    private sealed record StockRow(long ZoneId, decimal OnHand);

    private sealed record BalanceRow(long WarehouseId, long ZoneId, decimal OnHand);

    private sealed record PickTaskRow(long Id, string RequisitionNo);

    private sealed record PartnerRow(long Id);

    private sealed record PlanDetail(long Id, bool BlindCount, List<TaskRow> Tasks);

    private sealed record TaskRow(long Id, List<LineRow> Lines);

    private sealed record LineRow(long Id, long MaterialId, decimal? BookQuantity, decimal? VarianceQuantity);
}
