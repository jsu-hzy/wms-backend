namespace Wms.Contracts.Identity;

/// <summary>
/// 登录请求。
/// 密码字段永远只进不出 —— 任何响应里都不会出现它。
/// </summary>
/// <param name="UserName">登录名。</param>
/// <param name="Password">明文密码（只在传输层存在，服务端立刻哈希比对）。</param>
public sealed record LoginRequest(string UserName, string Password);

/// <summary>
/// 登录成功后的响应。
///
/// 为什么把 <see cref="Permissions"/> 一起返回？
/// 前端要靠它决定菜单和按钮显隐。但注意：**前端显隐只是体验，后端必须二次校验**，
/// 否则改个前端就能越权。所以同一份权限点既进 Token，也用于后端拦截。
/// </summary>
/// <param name="Token">JWT。</param>
/// <param name="ExpiresAt">过期时间（UTC）。</param>
/// <param name="UserName">登录名。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Permissions">权限点编码列表。</param>
public sealed record LoginResponse(
    string Token,
    DateTimeOffset ExpiresAt,
    string UserName,
    string DisplayName,
    IReadOnlyList<string> Permissions);

/// <summary>当前登录人信息（/api/auth/me 用）。</summary>
/// <param name="UserName">登录名。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Permissions">权限点编码列表。</param>
public sealed record CurrentUserResponse(
    string UserName,
    string DisplayName,
    IReadOnlyList<string> Permissions);
