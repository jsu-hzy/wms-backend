using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Outbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Outbound.Configurations;

/// <summary>
/// dbo.PickTask 的映射。
///
/// 三个数量列走 <see cref="QuantityConverter"/>；<c>Status</c> 显式转 byte，
/// 与数据库 tinyint 及 CHECK (Status BETWEEN 1 AND 8) 对齐。
///
/// 索引按真实访问模式建：
/// <c>(ZoneId, Status, CreatedAt)</c> 服务于 PDA 首页"按库区拉待领取任务"，
/// 第一列必须是 ZoneId —— 数据权限就是靠它过滤的。
/// </summary>
internal sealed class PickTaskConfiguration : IEntityTypeConfiguration<PickTask>
{
    public void Configure(EntityTypeBuilder<PickTask> builder)
    {
        builder.ToTable("PickTask");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.TaskNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.RequisitionNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.RequisitionOrderLineId);

        // 列在 docs/sql/08-remediation.sql 的 D4 里已建好（B3 才接线）
        builder.Property(x => x.RequisitionOrderLineNo);
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.ZoneId).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.OperatorId);
        builder.Property(x => x.ClaimedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.SubmittedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CancelReason).HasMaxLength(200);

        builder.Property(x => x.RequiredQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.AllocatedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.PickedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        // 这张表没有 CreatedBy/UpdatedBy，不实现 IAuditable，CreatedAt 必须显式声明由数据库生成
        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.TaskNo).IsUnique().HasDatabaseName("UQ_PickTask_No");

        builder.HasIndex(x => new { x.ZoneId, x.Status, x.CreatedAt })
            .HasDatabaseName("IX_PickTask_Zone_Status")
            .IncludeProperties(x => new { x.TaskNo, x.MaterialId, x.RequiredQuantity, x.PickedQuantity });

        builder.HasIndex(x => new { x.RequisitionNo, x.Status })
            .HasDatabaseName("IX_PickTask_Requisition");

        builder.HasIndex(x => new { x.OperatorId, x.Status })
            .HasDatabaseName("IX_PickTask_Operator")
            .IncludeProperties(x => x.TaskNo)
            .HasFilter("[OperatorId] IS NOT NULL");
    }
}
