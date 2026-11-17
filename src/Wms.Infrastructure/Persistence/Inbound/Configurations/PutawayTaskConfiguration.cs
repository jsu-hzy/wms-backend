using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inbound.Configurations;

/// <summary>
/// dbo.PutawayTask 的映射。
///
/// 三个货位字段（起始 / 推荐 / 实际）都只映射成列，不建导航：
/// 货位属于主数据域，跨上下文导航会让"每域一个 DbContext"失效。
/// </summary>
internal sealed class PutawayTaskConfiguration : IEntityTypeConfiguration<PutawayTask>
{
    public void Configure(EntityTypeBuilder<PutawayTask> builder)
    {
        builder.ToTable("PutawayTask");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.TaskNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.ReceiptOrderId).IsRequired();
        builder.Property(x => x.LabelId).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.FromLocationId).IsRequired();
        builder.Property(x => x.RecommendedLocationId);
        builder.Property(x => x.ToLocationId);
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.OperatorId);
        builder.Property(x => x.PutawayAt).HasColumnType("datetime2(3)");

        builder.Property(x => x.Quantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        // 这张表没有 CreatedBy/UpdatedAt，不实现 IAuditable，必须显式声明由数据库生成
        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.TaskNo).IsUnique().HasDatabaseName("UQ_PutawayTask_No");

        // 待上架列表（PDA 按顺序领任务）
        builder.HasIndex(x => x.CreatedAt)
            .HasDatabaseName("IX_PutawayTask_Pending")
            .IncludeProperties(x => new { x.TaskNo, x.LabelId, x.MaterialId, x.Quantity })
            .HasFilter("[Status] = 1");
    }
}
