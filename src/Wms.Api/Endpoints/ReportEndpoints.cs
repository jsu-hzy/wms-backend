using Wms.Application.Reports;

namespace Wms.Api.Endpoints;

/// <summary>
/// 报表端点。只读，全部要求登录。
/// 数据来源只有 vw_ 视图 —— 报表域没有写权限，也不碰业务表。
/// </summary>
public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reports").WithTags("报表").RequireAuthorization();

        group.MapGet("/inventory-onhand", async (
                IReportQueries queries,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.InventoryOnHandAsync(cancellationToken)))
            .WithSummary("库存现存量（物料 × 仓库 × 状态）");

        group.MapGet("/transaction-daily", async (
                IReportQueries queries,
                int? days,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.TransactionDailyAsync(days ?? 7, cancellationToken)))
            .WithSummary("库存流水日报（默认最近 7 天，最多 365 天）");

        group.MapGet("/pick-progress", async (
                IReportQueries queries,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.PickProgressAsync(cancellationToken)))
            .WithSummary("拣货任务进度（按库区 × 状态）");

        return app;
    }
}
