using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Identity;

namespace Wms.Infrastructure.Persistence.Identity.Configurations;

/// <summary>
/// dbo.Permission 的映射。
///
/// 这张表连 RowVersion 都没有 —— 权限点由脚本/迁移维护，不是日常改的数据，
/// 天生不需要并发控制。这是"按真实访问模式设计表"的一个例子：
/// 没有并发写的地方加并发令牌，只会让每次写入多带一个 WHERE 条件。
/// </summary>
internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permission");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.PermissionCode).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PermissionName).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PermissionType).HasConversion<byte>().IsRequired();
        builder.Property(x => x.ParentId);
        builder.Property(x => x.SortOrder).IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.HasIndex(x => x.PermissionCode).IsUnique().HasDatabaseName("UQ_Permission_Code");

        // 自引用外键（菜单树）。没有反向导航，所以用无泛型的 HasOne 声明
        builder.HasOne<Permission>()
            .WithMany()
            .HasForeignKey(x => x.ParentId)
            .HasConstraintName("FK_Permission_Parent")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
