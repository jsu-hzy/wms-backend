namespace Wms.Domain.Identity;

/// <summary>
/// 角色与权限点的绑定。复合主键 (RoleId, PermissionId)。
///
/// 这是 RBAC 的关键一跳：用户 → 角色 → 权限点。
/// 中间多这一层不是多余的 —— 正因为权限挂在角色上，
/// "新增一个拣货员"才只需要绑一次角色，而不是复制十几个权限点。
/// </summary>
public sealed class RolePermission
{
    /// <summary>角色。</summary>
    public long RoleId { get; private set; }

    /// <summary>权限点。</summary>
    public long PermissionId { get; private set; }

    /// <summary>导航属性：角色。</summary>
    public AppRole? Role { get; private set; }

    /// <summary>导航属性：权限点。</summary>
    public Permission? Permission { get; private set; }

    /// <summary>建立绑定。</summary>
    public static RolePermission Create(long roleId, long permissionId)
    {
        if (roleId <= 0)
        {
            throw new Common.DomainException("角色 Id 必须大于 0。");
        }

        if (permissionId <= 0)
        {
            throw new Common.DomainException("权限点 Id 必须大于 0。");
        }

        return new RolePermission { RoleId = roleId, PermissionId = permissionId };
    }
}
