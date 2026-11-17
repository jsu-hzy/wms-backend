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

        group.MapGet("/requisitions/{id:long}", async (
                long id,
                IRequisitionCommands commands,
                CancellationToken cancellationToken) =>
            {
                var dto = await commands.GetAsync(id, cancellationToken);
                return dto is null ? Results.NotFound() : Results.Ok(dto);
            })
            .WithSummary("要料单详情");

        return app;
    }
}
