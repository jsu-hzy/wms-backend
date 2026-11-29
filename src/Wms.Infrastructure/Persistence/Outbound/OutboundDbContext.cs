using Microsoft.EntityFrameworkCore;
using Wms.Domain.Common;
using Wms.Domain.Outbound;
using Wms.Infrastructure.Persistence.Inventory.Configurations;
using Wms.Infrastructure.Persistence.Outbound.Configurations;

namespace Wms.Infrastructure.Persistence.Outbound;

/// <summary>
/// 出库域的 DbContext：先接拣货任务，要料单与发货单随后补齐。
///
/// 它同样**没有**库存表的 DbSet：出库要扣库存，只能调
/// <c>IOutboundStockWriter</c>（分配 / 拣货 / 转在途），
/// 编译期就拿不到 InventoryBalance。
/// </summary>
public sealed class OutboundDbContext(DbContextOptions<OutboundDbContext> options) : DbContext(options)
{
    /// <summary>拣货任务单。</summary>
    public DbSet<PickTask> PickTasks => Set<PickTask>();

    /// <summary>要料单。</summary>
    public DbSet<RequisitionOrder> RequisitionOrders => Set<RequisitionOrder>();

    /// <summary>要料单行。</summary>
    public DbSet<RequisitionOrderLine> RequisitionOrderLines => Set<RequisitionOrderLine>();

    /// <summary>拣货扫码记录（成功与失败都留痕）。</summary>
    public DbSet<PickTaskScan> PickTaskScans => Set<PickTaskScan>();

    /// <summary>Outbox 事件发件箱。</summary>
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        modelBuilder.ApplyConfiguration(new PickTaskConfiguration());
        modelBuilder.ApplyConfiguration(new RequisitionOrderConfiguration());
        modelBuilder.ApplyConfiguration(new RequisitionOrderLineConfiguration());
        modelBuilder.ApplyConfiguration(new PickTaskScanConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
    }
}
