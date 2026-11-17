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

    /// <summary>签发者。</summary>
    public string Issuer { get; set; } = "Wms.Api";

    /// <summary>受众。</summary>
    public string Audience { get; set; } = "Wms.Client";

    /// <summary>对称密钥（HS256）。长度必须 ≥ 32 字节。</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>令牌有效期（分钟）。</summary>
    public int ExpiresMinutes { get; set; } = 480;
}
