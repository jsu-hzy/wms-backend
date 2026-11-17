using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Identity;

namespace Wms.Infrastructure.Persistence.Identity.Configurations;

/// <summary>
/// dbo.RolePermission 的映射。复合主键，无独立 Id。
/// </summary>
internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermission");

        builder.HasKey(x => new { x.RoleId, x.PermissionId });

        builder.HasOne(x => x.Role)
            .WithMany(r => r.PermissionBindings)
            .HasForeignKey(x => x.RoleId)
            .HasConstraintName("FK_RolePermission_Role")
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(x => x.Permission)
            .WithMany(p => p.RoleBindings)
            .HasForeignKey(x => x.PermissionId)
            .HasConstraintName("FK_RolePermission_Permission")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
