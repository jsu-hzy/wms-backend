using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Identity;

namespace Wms.Infrastructure.Persistence.Identity.Configurations;

/// <summary>
/// dbo.AppUser 的映射。
///
/// `EmployeeId` 只映射为普通列，不建导航 —— 原因见 <see cref="IdentityDbContext"/> 的说明。
/// </summary>
internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.ToTable("AppUser");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.UserName).HasMaxLength(50).IsRequired();
        builder.Property(x => x.PasswordHash).HasMaxLength(256).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(50).IsRequired();
        builder.Property(x => x.EmployeeId);
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.IsLocked).IsRequired();
        builder.Property(x => x.FailedLoginCount).IsRequired();
        builder.Property(x => x.LastLoginAt).HasColumnType("datetime2(3)");

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50);
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.UserName).IsUnique().HasDatabaseName("UQ_AppUser_UserName");
    }
}
