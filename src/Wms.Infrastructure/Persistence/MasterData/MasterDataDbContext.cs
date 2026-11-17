using Microsoft.EntityFrameworkCore;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.MasterData.Configurations;

namespace Wms.Infrastructure.Persistence.MasterData;

/// <summary>
/// 主数据域的 DbContext：只装 9 张主数据表。
///
/// 为什么每个域一个 DbContext，而不是一个大 DbContext 装 41 张表？
/// 1. 大 DbContext 的模型构建会随表数线性变慢，每次启动都要算一遍；
/// 2. 一次 SaveChanges 会检查全部 41 张表的变更，库存高频写入时这笔开销白花；
/// 3. 更重要的：域边界在编译期就有了物理约束 ——
///    出库域的用例根本拿不到 InventoryBalance 的 DbSet，想跨域改库存都做不到。
///
/// 代价是没有跨域事务。这正是设计想要的：跨域协作必须走接口（三个 StockWriter），
/// 不许用"一个事务里顺手改别人表"这种偷懒办法。
/// </summary>
public sealed class MasterDataDbContext(DbContextOptions<MasterDataDbContext> options) : DbContext(options)
{
    /// <summary>计量单位。</summary>
    public DbSet<Unit> Units => Set<Unit>();

    /// <summary>物料。</summary>
    public DbSet<Material> Materials => Set<Material>();

    /// <summary>单位换算。</summary>
    public DbSet<UnitConversion> UnitConversions => Set<UnitConversion>();

    /// <summary>仓库。</summary>
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();

    /// <summary>库区。</summary>
    public DbSet<Zone> Zones => Set<Zone>();

    /// <summary>货位。</summary>
    public DbSet<Location> Locations => Set<Location>();

    /// <summary>往来单位。</summary>
    public DbSet<Partner> Partners => Set<Partner>();

    /// <summary>员工。</summary>
    public DbSet<Employee> Employees => Set<Employee>();

    /// <summary>员工-库区绑定。</summary>
    public DbSet<EmployeeZone> EmployeeZones => Set<EmployeeZone>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        // 逐个显式注册，而不是 ApplyConfigurationsFromAssembly 扫全程序集：
        // 扫全程序集会把别的域的配置一起装进来，将来 DbContext 拆分就形同虚设。
        modelBuilder.ApplyConfiguration(new UnitConfiguration());
        modelBuilder.ApplyConfiguration(new MaterialConfiguration());
        modelBuilder.ApplyConfiguration(new UnitConversionConfiguration());
        modelBuilder.ApplyConfiguration(new WarehouseConfiguration());
        modelBuilder.ApplyConfiguration(new ZoneConfiguration());
        modelBuilder.ApplyConfiguration(new LocationConfiguration());
        modelBuilder.ApplyConfiguration(new PartnerConfiguration());
        modelBuilder.ApplyConfiguration(new EmployeeConfiguration());
        modelBuilder.ApplyConfiguration(new EmployeeZoneConfiguration());
    }
}
