using Microsoft.EntityFrameworkCore;
using Wms.Domain.Identity;
using Wms.Infrastructure.Persistence.Identity.Configurations;

namespace Wms.Infrastructure.Persistence.Identity;

/// <summary>
/// 身份与权限域的 DbContext：只装 RBAC 五张表。
///
/// 注意 `AppUser.EmployeeId` 在这里只映射成一个普通列，没有导航属性 ——
/// 因为 `Employee` 属于主数据域的上下文，跨上下文建导航会让"每域一个 DbContext"
/// 的隔离彻底失效（等于要求两个上下文共享跟踪状态）。
/// 数据库里的外键依然存在，只是 EF 不替我们做对象图关联；
/// 需要员工姓名时由查询自己 join，或调主数据域的查询接口。
///
/// 这是拆上下文必须付出的代价，也是它的价值：
/// 代价是一次显式 join，价值是没人能在出库用例里顺手改掉别人的表。
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    /// <summary>登录账号。</summary>
    public DbSet<AppUser> Users => Set<AppUser>();

    /// <summary>角色。</summary>
    public DbSet<AppRole> Roles => Set<AppRole>();

    /// <summary>权限点。</summary>
    public DbSet<Permission> Permissions => Set<Permission>();

    /// <summary>用户-角色绑定。</summary>
    public DbSet<UserRole> UserRoles => Set<UserRole>();

    /// <summary>角色-权限绑定。</summary>
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        modelBuilder.ApplyConfiguration(new AppUserConfiguration());
        modelBuilder.ApplyConfiguration(new AppRoleConfiguration());
        modelBuilder.ApplyConfiguration(new PermissionConfiguration());
        modelBuilder.ApplyConfiguration(new UserRoleConfiguration());
        modelBuilder.ApplyConfiguration(new RolePermissionConfiguration());
    }
}
