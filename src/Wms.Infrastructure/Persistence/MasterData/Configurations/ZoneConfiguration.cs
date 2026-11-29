using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.Zone 的映射。
///
/// <see cref="ZoneType"/> 显式转成 byte：数据库列是 tinyint，
/// 如果不写转换，EF 会按 int 存，建表时列类型就变成 int，与既定结构不符。
/// 这样"枚举值 ↔ 数据库值"有且只有一处对应关系，改枚举不会悄悄改掉数据含义。
/// </summary>
internal sealed class ZoneConfiguration : IEntityTypeConfiguration<Zone>
{
    public void Configure(EntityTypeBuilder<Zone> builder)
    {
        builder.ToTable("Zone");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.ZoneCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.ZoneName).HasMaxLength(64).IsRequired();

        builder.Property(x => x.ZoneType)
            .HasConversion<byte>()
            .IsRequired();

        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.IsCounting).IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50).HasDefaultValue("system");
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.ZoneCode).IsUnique().HasDatabaseName("UQ_Zone_Code");

        builder.HasOne(x => x.Warehouse)
            .WithMany(w => w.Zones)
            .HasForeignKey(x => x.WarehouseId)
            .HasConstraintName("FK_Zone_Warehouse")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
