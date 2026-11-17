using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Identity;

namespace Wms.Infrastructure.Persistence.Identity.Configurations;

/// <summary>
/// dbo.AppRole 的映射。
///
/// `CreatedAt` 必须显式声明"由数据库生成"：这张表没有 CreatedBy/UpdatedAt 列，
/// 不实现 IAuditable，审计拦截器不会填它。
/// 不声明的话，EF 会插入 0001-01-01，把数据库默认值覆盖掉且不报错。
/// </summary>
internal sealed class AppRoleConfiguration : IEntityTypeConfiguration<AppRole>
{
    public void Configure(EntityTypeBuilder<AppRole> builder)
    {
        builder.ToTable("AppRole");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.RoleCode).HasMaxLength(32).IsRequired();
        builder.Property(x => x.RoleName).HasMaxLength(64).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.RoleCode).IsUnique().HasDatabaseName("UQ_AppRole_Code");
    }
}
