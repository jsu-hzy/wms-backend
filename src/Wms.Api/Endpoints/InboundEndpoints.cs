using Wms.Application.Inbound;
using Wms.Contracts.Inbound;

namespace Wms.Api.Endpoints;

/// <summary>
/// 入库端点。全部要求登录；写操作额外要求 <c>inbound.receive</c> 权限点
/// （由 Program.cs 的中央守卫统一判定）。
///
/// 端点里看不到任何状态判断：状态迁移全在 <see cref="Wms.Domain.Inbound.ReceiptOrder"/>，
/// 这里是纯粹的"接参数 → 调用例 → 定状态码"。
/// </summary>
public static class InboundEndpoints
{
    private const int DefaultTake = 50;

    private const int MaxTake = 200;

    public static IEndpointRouteBuilder MapInboundEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/inbound").WithTags("入库").RequireAuthorization();

        group.MapPost("/receipts", async (
                CreateReceiptOrderRequest request,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateAsync(request, cancellationToken);
                return Results.Created($"/api/inbound/receipts/{id}", new { id });
            })
            .WithSummary("新建收货单（含明细）");

        group.MapGet("/receipts", async (
                IReceiptOrderQueries queries,
                byte? status,
                int? take,
                int? page,
                int? pageSize,
                CancellationToken cancellationToken) =>
            {
                if (page.HasValue || pageSize.HasValue)
                {
                    var currentPage = page ?? 1;
                    var size = pageSize ?? DefaultTake;

                    if (currentPage < 1 || size is < 1 or > MaxTake)
                    {
                        return Results.Problem(
                            detail: $"page 必须 ≥ 1，pageSize 必须在 1..{MaxTake} 之间。",
                            statusCode: StatusCodes.Status400BadRequest,
                            title: "分页参数不合法");
                    }

                    return Results.Ok(await queries.ListPagedAsync(status, currentPage, size, cancellationToken));
                }

                var legacySize = Math.Clamp(take ?? DefaultTake, 1, MaxTake);
                return Results.Ok(await queries.ListAsync(status, legacySize, cancellationToken));
            })
            .WithSummary("收货单列表（按状态筛选）");

        group.MapGet("/receipts/{id:long}", async (
                long id,
                IReceiptOrderQueries queries,
                CancellationToken cancellationToken) =>
            {
                var order = await queries.GetAsync(id, cancellationToken);
                return order is null ? Results.NotFound() : Results.Ok(order);
            })
            .WithSummary("收货单详情");

        group.MapPost("/receipts/{id:long}/lines/receive", async (
                long id,
                ReceiveLineRequest request,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.ReceiveLineAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("点收一行（全部行收完自动转「已收货」）");

        group.MapPost("/receipts/{id:long}/lines/{lineNumber:int}/inspect-start", async (
                long id,
                int lineNumber,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.StartInspectionAsync(id, lineNumber, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("开始质检");

        group.MapPost("/receipts/{id:long}/lines/inspect", async (
                long id,
                SubmitInspectionRequest request,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                var result = await commands.SubmitInspectionAsync(id, request, cancellationToken);

                // 200 + 摘要：操作员需要当场看到"合格多少、不合格多少、生成了哪张拒收单"
                return Results.Ok(result);
            })
            .WithSummary("提交质检结果：合格量转可用、不合格量扣减并生成拒收单");

        group.MapGet("/receipts/{id:long}/inspections", async (
                long id,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
                Results.Ok(await commands.ListInspectionsAsync(id, cancellationToken)))
            .WithSummary("收货单的质检记录");

        group.MapPost("/rejections/{id:long}/freeze", async (
                long id,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.FreezeRejectionAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("拒收转冻结待退：回补冻结库存并收口拒收单");

        group.MapPost("/receipts/{id:long}/rejections/{rejectId:long}/concession", async (
                long id,
                long rejectId,
                ConcessionRequest? request,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                var result = await commands.ApproveConcessionAsync(
                    id, rejectId, request ?? new ConcessionRequest(null), cancellationToken);
                return Results.Ok(result);
            })
            .WithSummary("让步接收：审批放行不合格量并回补可用库存");

        group.MapGet("/rejections", async (
                IReceiptOrderCommands commands,
                byte? status,
                int? take,
                CancellationToken cancellationToken) =>
                Results.Ok(await commands.ListRejectionsAsync(
                    status,
                    Math.Clamp(take ?? DefaultTake, 1, MaxTake),
                    cancellationToken)))
            .WithSummary("拒收单列表");

        group.MapPost("/rejections/{id:long}/handle", async (
                long id,
                HandleRejectRequest request,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.HandleRejectionAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("处置拒收单：2 退回供应商 / 3 报废（库存已在质检时扣减）");

        group.MapPost("/receipts/{id:long}/lines/{lineNumber:int}/putaway", async (
                long id,
                int lineNumber,
                long targetLocationId,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                var result = await commands.PutawayLineAsync(id, lineNumber, targetLocationId, cancellationToken);
                return Results.Ok(result);
            })
            .WithSummary("上架：把合格行从收货暂存位移到目标货位（同时写两条库存流水）");

        group.MapPost("/receipts/{id:long}/cancel", async (
                long id,
                IReceiptOrderCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.CancelAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("取消收货单（仅待收货状态）");

        return app;
    }
}
