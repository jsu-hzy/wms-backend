using Microsoft.EntityFrameworkCore;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Domain.Stocktake;
using Wms.Infrastructure.Persistence.Inventory.Configurations;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 库存域的 DbContext：标签、余额、流水（分配与快照后续补齐）。
///
/// 这是全项目**唯一**能改库存的地方。入库域、出库域都没有这个上下文的引用，
/// 它们只能通过 <c>IInboundStockWriter</c> / <c>IOutboundStockWriter</c> 请求库存域代为记账。
///
/// 为什么这条限制值得付出跨域调用（甚至跨事务）的代价？
/// 因为库存写错是灾难性的且极难事后修复：三个模块各写一套扣减逻辑，
/// 一旦出现账实不符，你连"是谁写错的"都定位不了。
/// 把写权限收进一个域，等于把这类 bug 的可能来源从 N 个降到 1 个。
/// </summary>
public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    /// <summary>标签。</summary>
    public DbSet<Label> Labels => Set<Label>();

    /// <summary>库存余额。</summary>
    public DbSet<InventoryBalance> Balances => Set<InventoryBalance>();

    /// <summary>库存流水（只增不改）。</summary>
    public DbSet<InventoryTransaction> Transactions => Set<InventoryTransaction>();

    /// <summary>库存占用记录。</summary>
    public DbSet<InventoryAllocation> Allocations => Set<InventoryAllocation>();

    /// <summary>盘点计划。</summary>
    public DbSet<StocktakePlan> StocktakePlans => Set<StocktakePlan>();

    /// <summary>盘点任务。</summary>
    public DbSet<StocktakeTask> StocktakeTasks => Set<StocktakeTask>();

    /// <summary>盘点明细。</summary>
    public DbSet<StocktakeLine> StocktakeLines => Set<StocktakeLine>();

    /// <summary>库存快照。</summary>
    public DbSet<InventorySnapshot> InventorySnapshots => Set<InventorySnapshot>();

    /// <summary>审计日志。</summary>
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>Outbox 事件发件箱。</summary>
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        modelBuilder.ApplyConfiguration(new LabelConfiguration());
        modelBuilder.ApplyConfiguration(new InventoryBalanceConfiguration());
        modelBuilder.ApplyConfiguration(new InventoryTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new InventoryAllocationConfiguration());
        modelBuilder.ApplyConfiguration(new StocktakePlanConfiguration());
        modelBuilder.ApplyConfiguration(new StocktakeTaskConfiguration());
        modelBuilder.ApplyConfiguration(new StocktakeLineConfiguration());
        modelBuilder.ApplyConfiguration(new InventorySnapshotConfiguration());
        modelBuilder.ApplyConfiguration(new AuditLogConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
    }
}
