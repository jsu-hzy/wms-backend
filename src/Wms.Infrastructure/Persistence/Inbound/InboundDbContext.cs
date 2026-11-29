using Microsoft.EntityFrameworkCore;
using Wms.Domain.Common;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.Inbound.Configurations;

namespace Wms.Infrastructure.Persistence.Inbound;

/// <summary>
/// 入库域的 DbContext：收货单、收货行、质检单、拒收单、上架任务五张表。
///
/// 与主数据的关联（物料、仓库、货位）只映射成普通列，不建导航 ——
/// 跨上下文的导航等于要求两个上下文共享跟踪状态，"每域一个 DbContext"就失效了。
/// 需要物料名称时由查询自己 join，或走主数据域的查询接口。
///
/// 注意入库域**没有**库存表的 DbSet，这是刻意的：
/// 入库想改库存，只能调库存域提供的 IInboundStockWriter，
/// 编译期就拿不到 InventoryBalance，想跨域偷改都做不到。
/// </summary>
public sealed class InboundDbContext(DbContextOptions<InboundDbContext> options) : DbContext(options)
{
    /// <summary>收货单。</summary>
    public DbSet<ReceiptOrder> ReceiptOrders => Set<ReceiptOrder>();

    /// <summary>收货单行。</summary>
    public DbSet<ReceiptOrderLine> ReceiptOrderLines => Set<ReceiptOrderLine>();

    /// <summary>质检单（IQC）。</summary>
    public DbSet<InspectionOrder> InspectionOrders => Set<InspectionOrder>();

    /// <summary>拒收单。</summary>
    public DbSet<RejectOrder> RejectOrders => Set<RejectOrder>();

    /// <summary>上架任务。</summary>
    public DbSet<PutawayTask> PutawayTasks => Set<PutawayTask>();

    /// <summary>写动作幂等键。</summary>
    public DbSet<WriteIdempotency> WriteIdempotency => Set<WriteIdempotency>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        modelBuilder.ApplyConfiguration(new ReceiptOrderConfiguration());
        modelBuilder.ApplyConfiguration(new ReceiptOrderLineConfiguration());
        modelBuilder.ApplyConfiguration(new InspectionOrderConfiguration());
        modelBuilder.ApplyConfiguration(new RejectOrderConfiguration());
        modelBuilder.ApplyConfiguration(new PutawayTaskConfiguration());
        modelBuilder.ApplyConfiguration(new WriteIdempotencyConfiguration());
    }
}
