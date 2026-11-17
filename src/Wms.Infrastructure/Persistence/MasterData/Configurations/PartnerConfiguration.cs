using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.Partner 的映射。
///
/// 数据库有 CHECK (PartnerType BETWEEN 1 AND 3)，映射层只负责值转换，
/// 不重复写业务校验 —— 同一条规则在两个地方各写一份，早晚会有一份忘记改。
/// </summary>
internal sealed class PartnerConfiguration : IEntityTypeConfiguration<Partner>
{
    public void Configure(EntityTypeBuilder<Partner> builder)
    {
        builder.ToTable("Partner");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.PartnerCode).HasMaxLength(32).IsRequired();
        builder.Property(x => x.PartnerName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.PartnerType).HasConversion<byte>().IsRequired();
        builder.Property(x => x.ContactPerson).HasMaxLength(50);
        builder.Property(x => x.ContactPhone).HasMaxLength(32);
        builder.Property(x => x.Address).HasMaxLength(200);
        builder.Property(x => x.IsActive).IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50).HasDefaultValue("system");
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.PartnerCode).IsUnique().HasDatabaseName("UQ_Partner_Code");
    }
}
