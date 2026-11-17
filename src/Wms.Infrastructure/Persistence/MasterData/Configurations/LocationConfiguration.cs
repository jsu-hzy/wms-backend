using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.Location 的映射。
///
/// 索引 (ZoneId, PickSequence) 是为 PDA 服务的：
/// 拣货员按库区筛选任务、再按拣货顺序走，这个索引让"下一个去哪"不用全表扫。
/// INCLUDE 里带上 LocationCode 和 IsActive，查询时不用回表。
/// </summary>
internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("Location");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
        builder.Property(x => x.AisleCode).HasMaxLength(8);
        builder.Property(x => x.RackNo).HasMaxLength(8);
        builder.Property(x => x.LevelNo);
        builder.Property(x => x.PositionNo).HasMaxLength(8);
        // PickSequence=0 同样会撞上"CLR 默认值 = 未赋值"的坑（0 是 CLR 默认值），
        // 所以这些列一律不配 HasDefaultValue，由 EF 显式写入真实值。
        builder.Property(x => x.IsMixAllowed).IsRequired();
        builder.Property(x => x.PickSequence).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();

        builder.Property(x => x.MaxCapacity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50).HasDefaultValue("system");
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.LocationCode).IsUnique().HasDatabaseName("UQ_Location_Code");
        builder.HasIndex(x => new { x.ZoneId, x.PickSequence })
            .HasDatabaseName("IX_Location_Zone")
            .IncludeProperties(x => new { x.LocationCode, x.IsActive });

        builder.HasOne(x => x.Zone)
            .WithMany(z => z.Locations)
            .HasForeignKey(x => x.ZoneId)
            .HasConstraintName("FK_Location_Zone")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
