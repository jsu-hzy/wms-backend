using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inbound.Configurations;

/// <summary>
/// dbo.InspectionOrder 的映射。
///
/// 两个容易踩的点：
/// 1. 领域属性叫 <c>Result</c>，数据库列叫 <c>InspectionResult</c> —— 必须显式映射列名，
///    否则 EF 会拼出不存在的列，且只在运行期报错；
/// 2. 待检看板的索引是**筛选索引**（只看 InspectionResult = 1），
///    筛选条件里必须写数据库列名而不是属性名。
/// </summary>
internal sealed class InspectionOrderConfiguration : IEntityTypeConfiguration<InspectionOrder>
{
    public void Configure(EntityTypeBuilder<InspectionOrder> builder)
    {
        builder.ToTable("InspectionOrder");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.InspectionNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.ReceiptOrderLineId).IsRequired();
        builder.Property(x => x.LabelId);
        builder.Property(x => x.MaterialId).IsRequired();

        builder.Property(x => x.InspectedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.QualifiedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.UnqualifiedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.Result)
            .HasColumnName("InspectionResult")
            .HasConversion<byte>()
            .IsRequired();

        builder.Property(x => x.InspectorId);
        builder.Property(x => x.InspectedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.ConcessionApprovedBy).HasMaxLength(50);
        builder.Property(x => x.Remark).HasMaxLength(500);

        // 这张表没有 CreatedBy/UpdatedAt，不实现 IAuditable，
        // 所以 CreatedAt 必须显式声明由数据库生成，否则 EF 会写 0001-01-01 覆盖默认值
        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.InspectionNo)
            .IsUnique()
            .HasDatabaseName("UQ_InspectionOrder_No");

        builder.HasIndex(x => new { x.ReceiptOrderLineId, x.Result })
            .HasDatabaseName("IX_InspectionOrder_Line");

        builder.HasIndex(x => x.CreatedAt)
            .HasDatabaseName("IX_InspectionOrder_Pending")
            .HasFilter("[InspectionResult] = 1");
    }
}
