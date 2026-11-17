namespace Wms.Domain.Identity;

/// <summary>
/// 用户与角色的绑定。复合主键 (UserId, RoleId)。
///
/// 为什么没有独立 Id？
/// 绑定本身没有身份，(用户, 角色) 就是它的身份。
/// 加一个自增 Id 只会多一个没人查询的列和一条多余的唯一索引。
/// </summary>
public sealed class UserRole
{
    /// <summary>用户。</summary>
    public long UserId { get; private set; }

    /// <summary>角色。</summary>
    public long RoleId { get; private set; }

    /// <summary>导航属性：用户。</summary>
    public AppUser? User { get; private set; }

    /// <summary>导航属性：角色。</summary>
    public AppRole? Role { get; private set; }

    /// <summary>建立绑定（属性是 private set，外部只能经工厂构造）。</summary>
    public static UserRole Create(long userId, long roleId)
    {
        if (userId <= 0)
        {
            throw new Common.DomainException("用户 Id 必须大于 0。");
        }

        if (roleId <= 0)
        {
            throw new Common.DomainException("角色 Id 必须大于 0。");
        }

        return new UserRole { UserId = userId, RoleId = roleId };
    }
}
