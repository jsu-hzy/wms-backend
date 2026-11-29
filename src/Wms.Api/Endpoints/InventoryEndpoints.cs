using Wms.Application.Inventory;
using Wms.Application.Stocktake;
using Wms.Contracts.Stocktake;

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

        // ---- 盘点单（有单据、有快照、可查历史） ----

        group.MapPost("/stocktake/plans", async (
                CreateStocktakePlanRequest request,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
            {
                var id = await useCases.CreatePlanAsync(request, cancellationToken);
                return Results.Created($"/api/inventory/stocktake/plans/{id}", new { id });
            })
            .WithSummary("建盘点计划（按库区生成任务，并把账面数量打成快照）");

        group.MapGet("/stocktake/plans", async (
                IStocktakeUseCases useCases,
                byte? status,
                int? take,
                CancellationToken cancellationToken) =>
                Results.Ok(await useCases.ListAsync(status, Math.Clamp(take ?? 50, 1, 200), cancellationToken)))
            .WithSummary("盘点计划列表");

        group.MapGet("/stocktake/plans/{id:long}", async (
                long id,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
            {
                var dto = await useCases.GetAsync(id, cancellationToken);
                return dto is null ? Results.NotFound() : Results.Ok(dto);
            })
            .WithSummary("盘点计划详情（含任务与明细快照）");

        group.MapPost("/stocktake/plans/{id:long}/start", async (
                long id,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
            {
                await useCases.StartAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("开始盘点");

        group.MapPost("/stocktake/plans/{id:long}/count", async (
                long id,
                RecordCountRequest request,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
            {
                await useCases.RecordCountAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("录入某行实盘数量");

        group.MapPost("/stocktake/plans/{id:long}/lines", async (
                long id,
                AddStocktakeLineRequest request,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
            {
                var lineId = await useCases.AddUnbookedLineAsync(id, request, cancellationToken);
                return Results.Created($"/api/inventory/stocktake/plans/{id}/lines/{lineId}", new { id = lineId });
            })
            .WithSummary("录入账外货：盘到了系统账面没有的货");

        group.MapPost("/stocktake/plans/{id:long}/lines/{lineId:long}/recheck", async (
                long id,
                long lineId,
                RecheckRequest request,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
            {
                await useCases.RecheckAsync(id, lineId, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("复盘差异行：第二人复核实盘数");

        group.MapPost("/stocktake/plans/{id:long}/post", async (
                long id,
                IStocktakeUseCases useCases,
                CancellationToken cancellationToken) =>
                Results.Ok(await useCases.PostAsync(id, cancellationToken)))
            .WithSummary("盘点过账：按快照差异调整库存，计划转已完成");

        return app;
    }
}
