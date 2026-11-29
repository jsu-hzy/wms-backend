namespace Wms.Api.Security;

/// <summary>
/// JWT 配置。绑定 appsettings 的 <c>Jwt</c> 节点。
///
/// 为什么密钥放配置而不是写死常量？
/// 写死的密钥一旦进 Git 就等于公开。开发环境用 dev 密钥可以，
/// 但生产必须由环境变量/密钥管理服务注入 —— 结构上先留出口，换的时候才不用改代码。
///
/// 密钥长度要求 ≥ 32 字节（256 位）：HS256 的密钥短于摘要长度会显著降低安全性。
/// 这条在启动时校验，而不是等到第一次签发令牌才炸。
/// </summary>
public sealed class JwtOptions
{
    /// <summary>配置节点名。</summary>
    public const string SectionName = "Jwt";

    /// <summary>开发/测试环境专用密钥，生产环境出现即拒绝启动。</summary>
    public const string DevelopmentKey = "dev-only-wms-signing-key-change-me-in-production-0123456789";

    /// <summary>
    /// 生产环境密钥校验：长度不足或仍是开发占位密钥时直接失败。
    /// 为什么在启动时抛？等第一次签发令牌才报错，等于把风险留到上线后。
    /// </summary>
    public static void EnsureSafeForEnvironment(string environmentName, string key)
    {
        if (environmentName is "Development" or "Test")
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
        {
            throw new InvalidOperationException("Jwt:Key 至少需要 32 个字符（256 位），请检查配置。");
        }

        if (string.Equals(key, DevelopmentKey, StringComparison.Ordinal)
            || key.Contains("change-me", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("dev-only", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "生产环境禁止使用开发默认 JWT 密钥，请通过环境变量或密钥管理服务注入 Jwt:Key。");
        }
    }

    /// <summary>签发者。</summary>
    public string Issuer { get; set; } = "Wms.Api";

    /// <summary>受众。</summary>
    public string Audience { get; set; } = "Wms.Client";

    /// <summary>对称密钥（HS256）。长度必须 ≥ 32 字节。</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>令牌有效期（分钟）。</summary>
    public int ExpiresMinutes { get; set; } = 480;
}
