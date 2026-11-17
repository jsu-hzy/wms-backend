using Wms.Domain.Common;

namespace Wms.Domain.Identity;

/// <summary>
/// 登录账号。
///
/// 为什么账号和员工是两张表？
/// 员工是人事实体（离职了历史作业还要显示姓名），账号是登录实体（离职即停用）。
/// 两者生命周期不同，合并会导致"离职后历史记录显示不出来"。
///
/// 为什么密码哈希放在领域对象里、但哈希算法放在基础设施层？
/// 领域关心的是"密码永不明文保存"这条规则；
/// 用什么算法（PBKDF2、BCrypt、Argon2）属于技术实现，会随安全要求变化。
/// 所以领域只接收一个已经算好的哈希字符串。
/// </summary>
public sealed class AppUser : AuditedEntity
{
    /// <summary>连续登录失败多少次后锁定账号。5 次是常见折中：足够挡住暴力试密码，又不会误伤手滑。</summary>
    public const int MaxFailedLoginAttempts = 5;

    /// <summary>登录名，唯一。</summary>
    public string UserName { get; private set; } = string.Empty;

    /// <summary>密码哈希（含盐）。绝不存明文，也绝不返回给前端。</summary>
    public string PasswordHash { get; private set; } = string.Empty;

    /// <summary>显示名，界面上展示的名字。</summary>
    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>关联员工（可空：管理员账号可能不对应具体员工）。</summary>
    public long? EmployeeId { get; private set; }

    /// <summary>是否启用。停用后不能登录，但历史操作记录仍保留。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>是否锁定（连续登录失败触发）。锁定与停用分开：一个是被攻击，一个是人事变动。</summary>
    public bool IsLocked { get; private set; }

    /// <summary>连续失败次数，登录成功后清零。</summary>
    public int FailedLoginCount { get; private set; }

    /// <summary>最后登录时间。</summary>
    public DateTime? LastLoginAt { get; private set; }

    /// <summary>导航属性：该用户的角色绑定。</summary>
    public ICollection<UserRole> RoleBindings { get; private set; } = [];

    /// <summary>
    /// 新建账号。密码由调用方先哈希再传入 —— 领域层不接触明文密码。
    /// </summary>
    public static AppUser Create(string userName, string passwordHash, string displayName, long? employeeId = null)
    {
        EnsureText(userName, "登录名", 50);
        EnsureText(displayName, "显示名", 50);
        EnsureHash(passwordHash);

        return new AppUser
        {
            UserName = userName.Trim(),
            PasswordHash = passwordHash,
            DisplayName = displayName.Trim(),
            EmployeeId = employeeId,
            IsActive = true,
            FailedLoginCount = 0
        };
    }

    /// <summary>改密码。改完应同时解锁并清零失败次数 —— 否则用户改完密码还是登不进去。</summary>
    public void ChangePassword(string passwordHash)
    {
        EnsureHash(passwordHash);

        PasswordHash = passwordHash;
        FailedLoginCount = 0;
        IsLocked = false;
    }

    /// <summary>
    /// 记录一次登录成功。
    /// 注意这里把失败次数清零：连续失败是"连续"的概念，成功一次就断了。
    /// </summary>
    public void RegisterLoginSuccess(DateTime occurredAt)
    {
        FailedLoginCount = 0;
        LastLoginAt = occurredAt;
    }

    /// <summary>
    /// 记录一次登录失败。达到阈值自动锁定。
    /// 为什么要锁定而不是一直让他试？因为不锁的话，慢速暴力破解可以无限次试下去。
    /// </summary>
    public void RegisterLoginFailure()
    {
        if (IsLocked)
        {
            return;
        }

        FailedLoginCount++;

        if (FailedLoginCount >= MaxFailedLoginAttempts)
        {
            IsLocked = true;
        }
    }

    /// <summary>解锁（管理员操作）。只清锁定标记，不动历史登录时间。</summary>
    public void Unlock() => IsLocked = false;

    /// <summary>停用账号。停用与锁定是两件事：停用是"这个人不该再进来了"。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>启用账号。</summary>
    public void Activate() => IsActive = true;

    /// <summary>
    /// 是否允许登录。把三条判断收在领域里，
    /// 免得登录服务写三个 if 且将来漏掉其中一条。
    /// </summary>
    public bool CanLogin() => IsActive && !IsLocked;

    private static void EnsureText(string value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{fieldName}不能为空。");
        }

        if (value.Trim().Length > maxLength)
        {
            throw new DomainException($"{fieldName}不能超过 {maxLength} 个字符，当前 {value.Trim().Length}。");
        }
    }

    private static void EnsureHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainException("密码哈希不能为空。");
        }

        // 数据库列是 nvarchar(256)：PBKDF2 的 salt+hash Base64 一般在 100 字符内，
        // 这里留出余量但提前拦住异常长的值，避免插入时才被数据库拒绝
        if (passwordHash.Length > 256)
        {
            throw new DomainException($"密码哈希长度不能超过 256 个字符，当前 {passwordHash.Length}。");
        }
    }
}
