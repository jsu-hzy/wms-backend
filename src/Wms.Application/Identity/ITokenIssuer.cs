using Wms.Domain.Identity;

namespace Wms.Application.Identity;

/// <summary>
/// 令牌签发抽象。
///
/// 实现放在 Api 层（认证属于应用边缘），Application 只声明"要给谁签发、带上什么"。
/// 这样换认证方案（JWT → OAuth2 → 自研票据）时，用例代码不受影响。
/// </summary>
public interface ITokenIssuer
{
    /// <summary>
    /// 为指定用户签发访问令牌。
    /// </summary>
    /// <param name="user">用户。</param>
    /// <param name="permissions">权限点编码（会被写进令牌的声明里）。</param>
    IssuedToken Issue(AppUser user, IReadOnlyCollection<string> permissions);
}

/// <summary>签发结果。</summary>
/// <param name="Token">令牌字符串。</param>
/// <param name="ExpiresAt">过期时间（UTC）。</param>
public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);
