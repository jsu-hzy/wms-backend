using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Api.Endpoints;

/// <summary>
/// 主数据查询端点。
///
/// 端点里只做三件事：取参数、调用例、返回结果。
/// 这里看不到任何 if/else 业务判断 —— 这是硬约束（AGENTS.md §3.3），
/// 检验标准是"把端点全删掉，业务规则还在不在"。查询类的规则在 SQL 的
/// where 条件和索引里，不在端点里。
/// </summary>
public static class MasterDataEndpoints
{
    /// <summary>单次查询的默认与上限条数。上限是防"一次拉全表"的兜底。</summary>
    private const int DefaultTake = 100;

    private const int MaxTake = 500;

    public static IEndpointRouteBuilder MapMasterDataEndpoints(this IEndpointRouteBuilder app)
    {
        // 所有主数据接口都要求登录。
        // 写操作额外的 masterdata.write 权限点由 Program.cs 里的中央守卫统一判定 ——
        // 见那里的说明：为什么这个粗粒度权限用路径守卫，而细粒度权限用端点过滤器。
        var group = app.MapGroup("/api/master-data").WithTags("主数据").RequireAuthorization();

        group.MapGet("/units", async (IUnitQueries queries, bool? isActive, CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListAsync(isActive, cancellationToken)))
            .WithSummary("单位列表");

        group.MapGet("/materials", async (
                IMaterialQueries queries,
                string? keyword,
                bool? isActive,
                int? take,
                CancellationToken cancellationToken) =>
            {
                // 把非法 take 收敛到合法区间，而不是直接报 400：
                // 查询参数写错不该让整个页面挂掉，返回一页正常数据更友好
                var size = Math.Clamp(take ?? DefaultTake, 1, MaxTake);
                return Results.Ok(await queries.ListAsync(keyword, isActive, size, cancellationToken));
            })
            .WithSummary("物料列表（编码或名称模糊搜索）");

        group.MapGet("/materials/{id:long}", async (
                long id,
                IMaterialQueries queries,
                CancellationToken cancellationToken) =>
            {
                var detail = await queries.GetAsync(id, cancellationToken);

                // 找不到返回 404 而不是空对象：空对象会让前端以为"查到了但所有字段都是空的"
                return detail is null ? Results.NotFound() : Results.Ok(detail);
            })
            .WithSummary("物料详情");

        group.MapGet("/warehouses", async (IWarehouseQueries queries, bool? isActive, CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListAsync(isActive, cancellationToken)))
            .WithSummary("仓库列表");

        group.MapGet("/zones", async (
                IWarehouseQueries queries,
                long? warehouseId,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListZonesAsync(warehouseId, cancellationToken)))
            .WithSummary("库区列表");

        group.MapGet("/locations", async (
                IWarehouseQueries queries,
                long? zoneId,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListLocationsAsync(zoneId, cancellationToken)))
            .WithSummary("货位列表（按拣货顺序）");

        group.MapGet("/partners", async (
                IPartnerQueries queries,
                byte? partnerType,
                bool? isActive,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListAsync(partnerType, isActive, cancellationToken)))
            .WithSummary("往来单位列表（查供应商/客户时自动包含“两者都是”）");

        group.MapGet("/employees", async (
                IEmployeeQueries queries,
                bool? isActive,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListAsync(isActive, cancellationToken)))
            .WithSummary("员工列表（含可作业库区）");

        // ── 写入 ────────────────────────────────────────────────
        // 端点只做"接参数 → 调用例 → 定状态码"，规则全在领域层与 validator 里

        group.MapPost("/materials", async (
                CreateMaterialRequest request,
                IMaterialCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateAsync(request, cancellationToken);

                // 201 + Location：调用方不用猜 Id 是多少，也不用自己拼详情地址
                return Results.Created($"/api/master-data/materials/{id}", new { id });
            })
            .WithSummary("新建物料");

        group.MapPut("/materials/{id:long}", async (
                long id,
                UpdateMaterialRequest request,
                IMaterialCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改物料");

        group.MapPatch("/materials/{id:long}/active", async (
                long id,
                bool active,
                IMaterialCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetActiveAsync(id, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用物料（不做物理删除）");

        group.MapPost("/units", async (
                CreateUnitRequest request,
                IUnitCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.CreateAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/units/{request.UnitCode.Trim()}", null);
            })
            .WithSummary("新建单位");

        group.MapPut("/units/{unitCode}", async (
                string unitCode,
                UpdateUnitRequest request,
                IUnitCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateAsync(unitCode, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改单位");

        group.MapPatch("/units/{unitCode}/active", async (
                string unitCode,
                bool active,
                IUnitCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetActiveAsync(unitCode, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用单位");

        group.MapPost("/partners", async (
                CreatePartnerRequest request,
                IPartnerCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/partners/{id}", new { id });
            })
            .WithSummary("新建往来单位");

        group.MapPut("/partners/{id:long}", async (
                long id,
                UpdatePartnerRequest request,
                IPartnerCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改往来单位");

        group.MapPatch("/partners/{id:long}/active", async (
                long id,
                bool active,
                IPartnerCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetActiveAsync(id, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用往来单位");

        // ── 仓库 / 库区 / 货位 ──────────────────────────────────

        group.MapPost("/warehouses", async (
                CreateWarehouseRequest request,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateWarehouseAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/warehouses/{id}", new { id });
            })
            .WithSummary("新建仓库");

        group.MapPut("/warehouses/{id:long}", async (
                long id,
                UpdateWarehouseRequest request,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateWarehouseAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改仓库名称");

        group.MapPatch("/warehouses/{id:long}/active", async (
                long id,
                bool active,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetWarehouseActiveAsync(id, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用仓库（下面还有启用库区时会拒绝）");

        group.MapPost("/zones", async (
                CreateZoneRequest request,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateZoneAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/zones/{id}", new { id });
            })
            .WithSummary("新建库区");

        group.MapPut("/zones/{id:long}", async (
                long id,
                UpdateZoneRequest request,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateZoneAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改库区");

        group.MapPatch("/zones/{id:long}/active", async (
                long id,
                bool active,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetZoneActiveAsync(id, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用库区（下面还有启用货位时会拒绝）");

        group.MapPost("/locations", async (
                CreateLocationRequest request,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateLocationAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/locations/{id}", new { id });
            })
            .WithSummary("新建货位");

        group.MapPut("/locations/{id:long}", async (
                long id,
                UpdateLocationRequest request,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateLocationAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改货位");

        group.MapPatch("/locations/{id:long}/active", async (
                long id,
                bool active,
                IOrganizationCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetLocationActiveAsync(id, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用货位");

        // ── 员工 ────────────────────────────────────────────────

        group.MapPost("/employees", async (
                CreateEmployeeRequest request,
                IEmployeeCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/employees/{id}", new { id });
            })
            .WithSummary("新建员工");

        group.MapPut("/employees/{id:long}", async (
                long id,
                UpdateEmployeeRequest request,
                IEmployeeCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改员工姓名");

        group.MapPatch("/employees/{id:long}/active", async (
                long id,
                bool active,
                IEmployeeCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetActiveAsync(id, active, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("启用/停用员工");

        group.MapPut("/employees/{id:long}/zones", async (
                long id,
                SetEmployeeZonesRequest request,
                IEmployeeCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.SetZonesAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("设置员工可作业库区（整体替换，直接决定 PDA 数据权限）");

        // ── 单位换算 ────────────────────────────────────────────

        group.MapGet("/unit-conversions", async (
                IUnitConversionQueries queries,
                long? materialId,
                CancellationToken cancellationToken) =>
                Results.Ok(await queries.ListAsync(materialId, cancellationToken)))
            .WithSummary("单位换算规则列表（可按物料过滤）");

        group.MapPost("/unit-conversions", async (
                CreateUnitConversionRequest request,
                IUnitConversionCommands commands,
                CancellationToken cancellationToken) =>
            {
                var id = await commands.CreateAsync(request, cancellationToken);
                return Results.Created($"/api/master-data/unit-conversions/{id}", new { id });
            })
            .WithSummary("新建单位换算规则");

        group.MapPut("/unit-conversions/{id:long}", async (
                long id,
                UpdateUnitConversionRequest request,
                IUnitConversionCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.UpdateAsync(id, request, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("修改换算率");

        group.MapDelete("/unit-conversions/{id:long}", async (
                long id,
                IUnitConversionCommands commands,
                CancellationToken cancellationToken) =>
            {
                await commands.DeleteAsync(id, cancellationToken);
                return Results.NoContent();
            })
            .WithSummary("删除换算规则（配置纠错，主数据里唯一的物理删除例外）");

        return app;
    }
}
