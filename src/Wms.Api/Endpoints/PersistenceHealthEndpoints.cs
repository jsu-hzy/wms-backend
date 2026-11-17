using Microsoft.EntityFrameworkCore;
using Wms.Infrastructure.Persistence.MasterData;

namespace Wms.Api.Endpoints;

/// <summary>
/// 持久化自检端点。
///
/// 为什么要有它：
/// EF 映射错了不会在编译期暴露 —— 列名写错、类型不匹配、导航属性配错，
/// 统统要等到真正发一条 SQL 才炸。这个端点就是"发一条最小 SQL"的地方，
/// 部署后第一时间就能确认"应用和数据库对得上"。
///
/// 为什么不做成 /health 的一部分：
/// /health 是给负载均衡用的，必须极快且不依赖数据库；
/// 数据库检查放进去，一旦数据库抖动，实例会被判定为不健康而全部摘除，反而放大了故障。
/// </summary>
public static class PersistenceHealthEndpoints
{
    public static IEndpointRouteBuilder MapPersistenceHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health/db", async (MasterDataDbContext db, CancellationToken cancellationToken) =>
        {
            // 只做 COUNT：不拉数据、不建跟踪，验证的是"能不能连上并且列能正确映射"
            var materials = await db.Materials.AsNoTracking().CountAsync(cancellationToken);
            var units = await db.Units.AsNoTracking().CountAsync(cancellationToken);
            var warehouses = await db.Warehouses.AsNoTracking().CountAsync(cancellationToken);
            var zones = await db.Zones.AsNoTracking().CountAsync(cancellationToken);
            var locations = await db.Locations.AsNoTracking().CountAsync(cancellationToken);

            return Results.Ok(new
            {
                status = "ok",
                database = db.Database.GetDbConnection().Database,
                masterData = new
                {
                    units,
                    materials,
                    warehouses,
                    zones,
                    locations
                }
            });
        })
        .WithTags("系统")
        .WithSummary("主数据映射自检（会真正查一次库）");

        return app;
    }
}
