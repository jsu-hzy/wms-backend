using Microsoft.EntityFrameworkCore;
using Wms.Application.Identity;
using Wms.Contracts.Identity;
using Wms.Domain.Common;
using Wms.Domain.Identity;
using Wms.Infrastructure.Persistence.Identity;

namespace Wms.Infrastructure.Identity;

/// <summary>
/// 登录用例实现。
///
/// 三条安全细节都在这里落地：
/// 1. 用户不存在与密码错误返回同一句提示 —— 否则等于送攻击者一个用户名探测器；
/// 2. 密码校验失败要计数，连续 5 次锁定 —— 挡住慢速暴力破解；
/// 3. 只有"启用且未锁定"的账号才能登录，判断收在领域方法 <c>CanLogin()</c> 里。
/// </summary>
internal sealed class AuthService(
    IdentityDbContext db,
    IPasswordHasher passwordHasher,
    ITokenIssuer tokenIssuer) : IAuthService
{
    /// <summary>统一的失败提示。改这句话要谨慎：不能透露"用户存不存在"。</summary>
    private const string InvalidCredentials = "用户名或密码错误。";

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrEmpty(request.Password))
        {
            throw new DomainException("用户名和密码都不能为空。");
        }

        var userName = request.UserName.Trim();

        var user = await db.Users
            .FirstOrDefaultAsync(x => x.UserName == userName, cancellationToken);

        if (user is null)
        {
            throw new DomainException(InvalidCredentials);
        }

        if (!passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            // 失败也要落库：连续失败计数是锁定策略的唯一依据。
            // 同样容忍并发冲突 —— 计一次失败的准确性，不值得让请求 500。
            user.RegisterLoginFailure();

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
            }

            throw new DomainException(InvalidCredentials);
        }

        // 密码对了才检查账号状态 —— 顺序很关键：
        // 密码错时不该透露"这个账号被锁了/停用了"，那同样是信息泄漏
        if (!user.CanLogin())
        {
            throw new DomainException(user.IsLocked
                ? $"账号已锁定（连续 {AppUser.MaxFailedLoginAttempts} 次密码错误），请联系管理员解锁。"
                : "账号已停用，请联系管理员。");
        }

        var permissions = await LoadPermissionsAsync(user.Id, cancellationToken);

        user.RegisterLoginSuccess(DateTime.Now);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // 写登录时间/失败次数是"统计性写入"，不是业务结果。
            // 浏览器里同时有别的请求（如 /auth/me、页面刷新）也会更新同一行，
            // 乐观锁一冲突就 500 会让用户明明密码正确却登不进去 —— 这不可接受。
            // 所以这里吞掉并发冲突：本次登录照常成功，只是这次的时间戳没落库。
            db.ChangeTracker.Clear();
        }

        var issued = tokenIssuer.Issue(user, permissions);

        return new LoginResponse(
            issued.Token,
            issued.ExpiresAt,
            user.UserName,
            user.DisplayName,
            permissions);
    }

    public async Task<CurrentUserResponse?> GetCurrentAsync(string userName, CancellationToken cancellationToken)
    {
        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserName == userName && x.IsActive, cancellationToken);

        if (user is null)
        {
            return null;
        }

        var permissions = await LoadPermissionsAsync(user.Id, cancellationToken);

        return new CurrentUserResponse(user.UserName, user.DisplayName, permissions);
    }

    /// <summary>
    /// 取用户的全部权限点编码：用户 → 角色 → 权限。
    ///
    /// 只取"角色启用"的绑定：角色被停用后权限应立即失效，
    /// 否则停用角色就只是一个摆设。
    /// </summary>
    private async Task<IReadOnlyList<string>> LoadPermissionsAsync(long userId, CancellationToken cancellationToken) =>
        await db.UserRoles
            .AsNoTracking()
            .Where(binding => binding.UserId == userId && binding.Role!.IsActive)
            .SelectMany(binding => binding.Role!.PermissionBindings)
            .Select(link => link.Permission!.PermissionCode)
            .Distinct()
            .OrderBy(code => code)
            .ToListAsync(cancellationToken);
}
