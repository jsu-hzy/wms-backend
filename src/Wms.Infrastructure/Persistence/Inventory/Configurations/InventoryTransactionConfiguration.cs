using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inventory;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>
/// dbo.InventoryTransaction 的映射。
///
/// 注意主键是**非聚集**、聚集索引建在 (OccurredAt, Id) 上：
/// 流水表是追尾写入 + 按时间范围查询，聚集索引按时间更贴合访问模式；
/// 而且 SQL Server 分区要求分区列必须包含在聚集索引里 ——
/// 现在这样建，将来按月分区只需加分区函数，不用重建表。
///
/// 这张表在应用层没有任何修改路径：领域类不提供 update 方法，
/// 配置里也不给它导航与级联。流水只增不改是硬约束。
/// </summary>
internal sealed class InventoryTransactionConfiguration : IEntityTypeConfiguration<InventoryTransaction>
{
    public void Configure(EntityTypeBuilder<InventoryTransaction> builder)
    {
        builder.ToTable("InventoryTransaction");

        builder.HasKey(x => x.Id).IsClustered(false);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.BalanceId);
        builder.Property(x => x.LabelId).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.ZoneId).IsRequired();
        builder.Property(x => x.LocationId).IsRequired();
        builder.Property(x => x.BatchNo).HasMaxLength(50);
        builder.Property(x => x.MoveType).HasConversion<byte>().IsRequired();

        // 三个数量用裸 decimal：增量可以是负数，而 Quantity 不允许负数
        builder.Property(x => x.QuantityDelta).HasPrecision(18, 4).IsRequired();
        builder.Property(x => x.BeforeOnHand).HasPrecision(18, 4).IsRequired();
        builder.Property(x => x.AfterOnHand).HasPrecision(18, 4).IsRequired();

        builder.Property(x => x.SourceType).IsRequired();
        builder.Property(x => x.SourceNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.SourceLineNo);
        builder.Property(x => x.OperatorId);
        builder.Property(x => x.Remark).HasMaxLength(200);

        builder.Property(x => x.OccurredAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        // 聚集索引：按时间追尾写入 + 时间范围查询
        builder.HasIndex(x => new { x.OccurredAt, x.Id })
            .IsClustered()
            .HasDatabaseName("CIX_InventoryTransaction_OccurredAt");

        builder.HasIndex(x => new { x.MaterialId, x.OccurredAt })
            .HasDatabaseName("IX_InventoryTransaction_Material")
            .IncludeProperties(x => new { x.QuantityDelta, x.MoveType });

        builder.HasIndex(x => new { x.SourceType, x.SourceNo })
            .HasDatabaseName("IX_InventoryTransaction_Source")
            .IncludeProperties(x => new { x.LabelId, x.QuantityDelta, x.OccurredAt });

        builder.HasIndex(x => new { x.LabelId, x.OccurredAt })
            .HasDatabaseName("IX_InventoryTransaction_Label");
    }
}
