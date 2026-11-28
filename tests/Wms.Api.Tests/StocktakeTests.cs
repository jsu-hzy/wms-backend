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
        "inbound.view", "inbound.receive",
        "outbound.pick.claim", "inventory.view"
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

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..10]}";

    private static async Task<long> WarehouseIdAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        return warehouses!.First(x => !x.IsVirtual).Id;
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

    private sealed record PlanDetail(long Id, bool BlindCount, List<TaskRow> Tasks);

    private sealed record TaskRow(long Id, List<LineRow> Lines);

    private sealed record LineRow(long Id, decimal? BookQuantity, decimal? VarianceQuantity);
}
