namespace Wms.Domain.Identity;

/// <summary>
/// 权限点，靠编码判断，如 <c>outbound.pick.submit</c>。
///
/// 为什么用"域.模块.动作"这种三段式编码？
/// 因为它在代码里出现频率极高（每个受保护接口一个），字符串必须自解释、
/// 且排序后天然按业务域聚在一起，排查"这个人为什么能提交拣货"时一眼就能扫到。
///
/// 为什么不继承 AuditedEntity？数据库里 `Permission` 只有 `CreatedAt`，
/// 连 `RowVersion` 都没有 —— 权限点是配置，由迁移/脚本维护，不是日常改的数据。
/// </summary>
public sealed class Permission
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>权限点编码，唯一。</summary>
    public string PermissionCode { get; private set; } = string.Empty;

    /// <summary>权限点名称。</summary>
    public string PermissionName { get; private set; } = string.Empty;

    /// <summary>类型：菜单 / 操作点 / 接口。</summary>
    public PermissionType PermissionType { get; private set; }

    /// <summary>父级权限（菜单树用）。</summary>
    public long? ParentId { get; private set; }

    /// <summary>排序值，小的在前。</summary>
    public int SortOrder { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>导航属性：拥有该权限的角色绑定。</summary>
    public ICollection<RolePermission> RoleBindings { get; private set; } = [];

    /// <summary>新建权限点。</summary>
    public static Permission Create(
        string permissionCode,
        string permissionName,
        PermissionType permissionType,
        long? parentId = null,
        int sortOrder = 0)
    {
        if (string.IsNullOrWhiteSpace(permissionCode))
        {
            throw new Common.DomainException("权限点编码不能为空。");
        }

        if (string.IsNullOrWhiteSpace(permissionName))
        {
            throw new Common.DomainException("权限点名称不能为空。");
        }

        if (!Enum.IsDefined(permissionType))
        {
            throw new Common.DomainException($"权限点类型 {(byte)permissionType} 不是合法值，只允许 1~3。");
        }

        return new Permission
        {
            PermissionCode = permissionCode.Trim(),
            PermissionName = permissionName.Trim(),
            PermissionType = permissionType,
            ParentId = parentId,
            SortOrder = sortOrder
        };
    }
}
