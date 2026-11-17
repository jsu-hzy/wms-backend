using Wms.Contracts.Identity;

namespace Wms.Application.Identity;

/// <summary>
/// 登录用例。
///
/// 为什么失败时统一返回"用户名或密码错误"？
/// 如果分开提示"用户不存在"和"密码错误"，等于给攻击者一个用户名探测器。
/// 这条细节在安全评审里几乎必问。
/// </summary>
public interface IAuthService
{
    /// <summary>
    /// 登录。成功返回令牌与权限点；失败抛 <c>DomainException</c>（全局中间件转 422）。
    /// </summary>
    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    /// <summary>按登录名取当前用户信息（/me 用），找不到返回 null。</summary>
    Task<CurrentUserResponse?> GetCurrentAsync(string userName, CancellationToken cancellationToken);
}
