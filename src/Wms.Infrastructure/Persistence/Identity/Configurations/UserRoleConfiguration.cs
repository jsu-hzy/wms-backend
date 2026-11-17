using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Identity;

namespace Wms.Infrastructure.Persistence.Identity.Configurations;

/// <summary>
/// dbo.UserRole 的映射。复合主键，无独立 Id。
/// </summary>
internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("UserRole");

        builder.HasKey(x => new { x.UserId, x.RoleId });

        builder.HasOne(x => x.User)
            .WithMany(u => u.RoleBindings)
            .HasForeignKey(x => x.UserId)
            .HasConstraintName("FK_UserRole_User")
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(x => x.Role)
            .WithMany(r => r.UserBindings)
            .HasForeignKey(x => x.RoleId)
            .HasConstraintName("FK_UserRole_Role")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
