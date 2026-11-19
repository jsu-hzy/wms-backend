using Wms.Application.Inventory;

namespace Wms.Api.Endpoints;

/// <summary>
/// 库存端点：对账。
///
/// 为什么把对账做成接口而不是只做后台 Job？
/// 因为它既要能定时跑（早发现），也要能"现在就跑一次"（排查时立刻验证）。
/// 两条路径复用同一个用例 <see cref="IInventoryReconciliation"/>，
/// 不会出现"Job 和接口各写一套口径"的典型问题。
/// </summary>
public static class InventoryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/inventory").WithTags("库存").RequireAuthorization();

        group.MapGet("/reconcile", async (
                IInventoryReconciliation reconciliation,
                CancellationToken cancellationToken) =>
            {
                var report = await reconciliation.ReconcileAsync(cancellationToken);

                // 有差异返回 200 + 明细而不是 500：
                // 对账发现差异是"正常业务结果"，不是服务故障；
                // 前端/巡检脚本按 mismatchCount 判断是否需要告警。
                return Results.Ok(report);
            })
            .WithSummary("库存对账：SUM(流水) 与余额比对，返回不一致明细");

        group.MapGet("/balances", async (
                IInventoryQueries queries,
                long? warehouseId,
                long? materialId,
                int? take,
                CancellationToken cancellationToken) =>
            {
                var size = Math.Clamp(take ?? 200, 1, 1000);
                return Results.Ok(await queries.ListBalancesAsync(warehouseId, materialId, size, cancellationToken));
            })
            .WithSummary("库存余额明细（盘点用：带 BalanceId）");

        group.MapPost("/stocktake/post", async (
                StocktakePostRequest request,
                IStocktakeStockWriter writer,
                CancellationToken cancellationToken) =>
            {
                var result = await writer.PostAsync(request, cancellationToken);
                return Results.Ok(result);
            })
            .WithSummary("盘点过账：以实盘数为准调平余额，写盘盈/盘亏流水（整单一个事务，同单不可重复过账）");

        return app;
    }
}
