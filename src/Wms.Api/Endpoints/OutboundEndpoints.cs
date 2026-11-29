using System.Security.Claims;
using Wms.Application.MasterData;
using Wms.Application.Outbound;
using Wms.Contracts.Outbound;

namespace Wms.Api.Endpoints;

/// <summary>
/// 出库端点。写操作由 Program.cs 的中央守卫要求 <c>outbound.pick.claim</c> 权限点。
/// </summary>
public static class OutboundEndpoints
{
    public static IEndpointRouteBuilder MapOutboundEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/outbound").WithTags("出库").RequireAuthorization();

        group.MapPost("/requisitions", async (
                CreateRequisitionRequest request,
                IRequisitionCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateAsync(request, cancellationToken);
                return Results.Created($"/api/outbound/requisitions/{id}", new { id });
            })
            .WithSummary("新建要料单并立即分配库存（分配不到则整单失败）");

        group.MapPost("/requisitions/{id:long}/release", async (
                long id,
                IRequisitionCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.ReleaseAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("释放占用：撤销分配，单据回到新建（已拣货的行不允许）");

        group.MapPost("/requisitions/{id:long}/ship", async (
                long id,
                IRequisitionCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.ShipAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("发货：把已拣出的货转入在途虚仓");

        group.MapGet("/requisitions", async (
                IOutboundQueries queries,
                byte? status,
                int? take,
                CancellationToken cancellationToken) =>
            {
                var size = Math.Clamp(take ?? 50, 1, 200);
                return Results.Ok(await queries.ListRequisitionsAsync(status, size, cancellationToken));
            })
            .WithSummary("要料单列表（按状态筛选）");

        group.MapGet("/pick-tasks", async (
                HttpContext httpContext,
                IOutboundQueries queries,
                IEmployeeZoneAccess zoneAccess,
                byte? status,
                long? zoneId,
                int? take,
                int? page,
                int? pageSize,
                CancellationToken cancellationToken) =>
            {
                if (!long.TryParse(httpContext.User.FindFirstValue("employee_id"), out var employeeId))
                {
                    return Results.Problem(
                        detail: "当前账号未绑定员工，无法查看拣货任务。",
                        statusCode: StatusCodes.Status422UnprocessableEntity,
                        title: "业务规则不允许该操作");
                }

                var allowed = await zoneAccess.GetZoneIdsAsync(employeeId, cancellationToken);

                // 新分页契约：带 page/pageSize 时返回 { items, page, pageSize, total }；
                // 不带时保留原来的数组响应，避免一次性打断现有 PDA 页面。
                if (page.HasValue || pageSize.HasValue)
                {
                    var currentPage = page ?? 1;
                    var size = pageSize ?? 50;

                    if (currentPage < 1 || size is < 1 or > 200)
                    {
                        return Results.Problem(
                            detail: "page 必须 ≥ 1，pageSize 必须在 1..200 之间。",
                            statusCode: StatusCodes.Status400BadRequest,
                            title: "分页参数不合法");
                    }

                    return Results.Ok(await queries.ListPickTasksPagedAsync(
                        status, zoneId, allowed, currentPage, size, cancellationToken));
                }

                var legacySize = Math.Clamp(take ?? 100, 1, 200);
                return Results.Ok(await queries.ListPickTasksAsync(status, zoneId, allowed, legacySize, cancellationToken));
            })
            .WithSummary("拣货任务列表（按状态/库区筛选，PDA 作业用）");

        group.MapGet("/requisitions/{id:long}", async (
                long id,
                IRequisitionCommands commands,
                CancellationToken cancellationToken) =>
            {
                var dto = await commands.GetAsync(id, cancellationToken);
                return dto is null ? Results.NotFound() : Results.Ok(dto);
            })
            .WithSummary("要料单详情");

        group.MapPost("/pick-tasks/{id:long}/claim", async (
                long id,
                HttpContext httpContext,
                IPickTaskCommands commands,
                IOutboundQueries queries,
                IEmployeeZoneAccess zoneAccess,
                CancellationToken cancellationToken) =>
            {
                // 操作人取自令牌里的 employee_id，不再接受客户端传参：
                // 由调用方指定 operatorId 等于允许冒用他人工号领取任务，
                // 出了错也追不到真人。
                var raw = httpContext.User.FindFirstValue("employee_id");

                if (!long.TryParse(raw, out var operatorId))
                {
                    return Results.Problem(
                        detail: "当前账号未绑定员工，无法领取任务。请先在「员工」里绑定账号后再作业。",
                        statusCode: StatusCodes.Status422UnprocessableEntity,
                        title: "业务规则不允许该操作");
                }

                var taskZoneId = await queries.GetPickTaskZoneIdAsync(id, cancellationToken);

                if (taskZoneId is null)
                {
                    return Results.NotFound();
                }

                var allowed = await zoneAccess.GetZoneIdsAsync(operatorId, cancellationToken);

                if (!allowed.Contains(taskZoneId.Value))
                {
                    return Results.Problem(
                        detail: "该任务不在当前账号绑定的库区内，不能领取。",
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "越权操作");
                }

                await commands.ClaimAsync(id, operatorId, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("领取拣货任务（操作人取自登录身份）");

        group.MapPost("/pick-tasks/{id:long}/start", async (
                long id,
                IPickTaskCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.StartPickingAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("开始拣货（到达货位后）");

        group.MapPost("/pick-tasks/{id:long}/scan", async (
                long id,
                decimal quantity,
                string? labelCode,
                HttpContext httpContext,
                IPickTaskCommands commands,
                CancellationToken cancellationToken) =>
            {
                // 操作人取自令牌：和领取任务一样，不能由客户端传别人工号
                var raw = httpContext.User.FindFirstValue("employee_id");
                long? operatorId = long.TryParse(raw, out var parsed) ? parsed : null;

                await commands.ScanAsync(id, quantity, labelCode, operatorId, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("扫码拣货（可传 labelCode 校验物料/效期/库区）");

        group.MapPost("/pick-tasks/{id:long}/submit", async (
                long id,
                IPickTaskCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SubmitAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("提交拣货（扣减库存并写流水）");

        group.MapGet("/allocations/orphans", async (
                IAllocationAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var orphans = await admin.ListOrphansAsync(cancellationToken);

                // 有孤儿占用返回 200 + 明细：这是"体检结果"，不是服务故障，
                // 巡检脚本按返回值是否为空决定要不要告警
                return Results.Ok(orphans);
            })
            .WithSummary("列出孤儿占用（有占用、无对应要料单）");

        group.MapPost("/allocations/release", async (
                string sourceNo,
                IAllocationAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var released = await admin.ReleaseBySourceNoAsync(sourceNo, cancellationToken);
                return Results.Ok(new { sourceNo, released });
            })
            .WithSummary("按来源单号释放占用（清理孤儿数据用）");

        return app;
    }
}
