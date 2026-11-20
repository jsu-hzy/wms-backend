using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Wms.Api.Security;

namespace Wms.Api.Tests;

/// <summary>
/// 用 <see cref="WebApplicationFactory{TEntryPoint}"/> 跑真实 HTTP 管道。
///
/// 为什么泛型参数是 <see cref="JwtOptions"/> 而不是 Program？
/// top-level statements 生成的 <c>Program</c> 是 internal，测试程序集引用不到；
/// 而工厂只需要一个"能定位到 Wms.Api 程序集"的公开类型 —— 挑一个公开且非静态的即可
///（静态类不能当泛型参数，这一点先踩到了）。
/// 这样就不必为了测试给 Program.cs 加 <c>public partial class Program { }</c>，
/// 生产代码一行都不用动。
///
/// 令牌由测试自己签，而不是调 /api/auth/login：
/// 登录会更新 AppUser.LastLoginAt（一次 UPDATE），而本轮要求集成测试严格只读。
/// </summary>
public sealed class WmsApiFactory : WebApplicationFactory<JwtOptions>
{
    /// <summary>
    /// 测试库连接串（延迟解析：只有真正起宿主时才读文件/环境变量）。
    ///
    /// 优先级：环境变量 WMS_TEST_CONNECTION_STRING &gt; appsettings.Test.json。
    /// 默认指向 WmsDb_Test，**不是**开发库 WmsDb —— 后续写入类用例会插数据，
    /// 落到开发库上就是把测试数据混进真实数据里。
    /// </summary>
    private static readonly Lazy<string> TestConnectionString = new(ResolveTestConnectionString);

    /// <summary>
    /// 把应用的连接串换成测试库。
    ///
    /// 这是唯一的改动点：不去改 Program.cs、不去改 appsettings.json，
    /// 只在测试宿主里覆盖配置项 ConnectionStrings:WmsDb。
    /// EnvironmentName 设为 Test，日志级别等也随 appsettings.Test.json 走。
    /// </summary>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:WmsDb"] = TestConnectionString.Value
            }));
    }

    private static string ResolveTestConnectionString()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("WMS_TEST_CONNECTION_STRING");
        var connectionString = !string.IsNullOrWhiteSpace(fromEnvironment)
            ? fromEnvironment
            : ReadFromTestSettings();

        // 最后一道保险：绝不允许测试宿主连到开发库。
        // 配置写错（比如复制了 appsettings.json）时，这里直接失败，
        // 而不是"跑完测试才发现开发库被写脏了"。
        var normalized = connectionString.Replace(" ", string.Empty);
        if (normalized.Contains("Database=WmsDb;", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith("Database=WmsDb", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "测试宿主拒绝连接开发库 WmsDb。请先跑 tools/create-test-db.ps1，或检查 appsettings.Test.json。");
        }

        return connectionString;
    }

    private static string ReadFromTestSettings()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.Test.json");

        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"找不到测试配置 {path}。请确认 csproj 里 appsettings.Test.json 配了 CopyToOutputDirectory。");
        }

        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.Test.json", optional: false)
            .Build();

        return configuration.GetConnectionString("WmsDb")
            ?? throw new InvalidOperationException("appsettings.Test.json 缺少 ConnectionStrings:WmsDb。");
    }

    /// <summary>带指定权限点构造客户端；不传权限点表示"已登录但无任何权限"。</summary>
    public HttpClient CreateClientWithPermissions(params string[] permissions)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", IssueToken(permissions));
        return client;
    }

    /// <summary>
    /// 按生产实现的同一套参数签发 JWT（HS256 + sub/uid/perm）。
    /// 声明口径必须与 <c>JwtTokenIssuer</c> 保持一致，否则测出来的 401/403 是无意义的。
    /// </summary>
    private string IssueToken(IReadOnlyCollection<string> permissions)
    {
        var jwt = Services.GetRequiredService<IConfiguration>().GetSection("Jwt");

        var key = jwt["Key"] ?? throw new InvalidOperationException("appsettings 缺少 Jwt:Key。");
        var issuer = jwt["Issuer"] ?? "Wms.Api";
        var audience = jwt["Audience"] ?? "Wms.Client";
        var expiresMinutes = int.TryParse(jwt["ExpiresMinutes"], out var minutes) ? minutes : 480;

        var now = DateTime.UtcNow;

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "api-test-user"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("display_name", "API 集成测试"),
            new("uid", "1")
        };

        claims.AddRange(permissions.Select(code => new Claim("perm", code)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(expiresMinutes),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
