using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.EmployeeZone 的映射。
///
/// 复合主键 (EmployeeId, ZoneId)：
/// 既是主键也是唯一约束 —— 同一个人绑同一个库区两次没有意义，
/// 用复合主键让这条规则由数据库强制，而不是靠应用层"记得先查重"。
/// </summary>
internal sealed class EmployeeZoneConfiguration : IEntityTypeConfiguration<EmployeeZone>
{
    public void Configure(EntityTypeBuilder<EmployeeZone> builder)
    {
        builder.ToTable("EmployeeZone");

        builder.HasKey(x => new { x.EmployeeId, x.ZoneId });

        // 这张表没有 CreatedBy/UpdatedAt 等列，不实现 IAuditable，审计拦截器不管它。
        // 所以必须在这里显式声明"值由数据库生成"：
        // 否则 EF 会把未赋值的 DateTime 当成 0001-01-01 插进去，覆盖数据库默认值，
        // 结果就是"绑定于公元 1 年"，而且不报错。
        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.HasOne(x => x.Employee)
            .WithMany(e => e.ZoneBindings)
            .HasForeignKey(x => x.EmployeeId)
            .HasConstraintName("FK_EmployeeZone_Employee")
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(x => x.Zone)
            .WithMany(z => z.EmployeeBindings)
            .HasForeignKey(x => x.ZoneId)
            .HasConstraintName("FK_EmployeeZone_Zone")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
