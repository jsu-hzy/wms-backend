namespace Wms.Domain.Identity;

/// <summary>
/// 角色。权限不直接授给用户，而是授给角色 ——
/// 否则"新增一个拣货员"就要复制粘贴一整套权限点，早晚漏一个。
///
/// 为什么它不继承 <see cref="Common.AuditedEntity"/>？
/// 看数据库定义就知道：`AppRole` 只有 `CreatedAt` 和 `RowVersion`，
/// 没有 `CreatedBy`/`UpdatedAt` 列。硬套基类会让 EF 去找不存在的列。
/// 这条差异值得保留 —— 角色是低频配置项，不需要追踪"谁改的"。
/// </summary>
public sealed class AppRole
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>角色编码，如 ADMIN / PICKER。唯一。</summary>
    public string RoleCode { get; private set; } = string.Empty;

    /// <summary>角色名称。</summary>
    public string RoleName { get; private set; } = string.Empty;

    /// <summary>是否启用。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>导航属性：该角色下的用户绑定。</summary>
    public ICollection<UserRole> UserBindings { get; private set; } = [];

    /// <summary>导航属性：该角色拥有的权限绑定。</summary>
    public ICollection<RolePermission> PermissionBindings { get; private set; } = [];

    /// <summary>新建角色。</summary>
    public static AppRole Create(string roleCode, string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleCode))
        {
            throw new Common.DomainException("角色编码不能为空。");
        }

        if (string.IsNullOrWhiteSpace(roleName))
        {
            throw new Common.DomainException("角色名称不能为空。");
        }

        return new AppRole
        {
            RoleCode = roleCode.Trim(),
            RoleName = roleName.Trim(),
            IsActive = true
        };
    }

    /// <summary>改名。</summary>
    public void Rename(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            throw new Common.DomainException("角色名称不能为空。");
        }

        RoleName = roleName.Trim();
    }

    /// <summary>停用角色。停用后角色下的权限不再生效。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>启用角色。</summary>
    public void Activate() => IsActive = true;
}
