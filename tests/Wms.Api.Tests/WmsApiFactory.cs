using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    /// <summary>测试库名（与 tools/create-test-db.ps1 里的硬编码保持一致）。</summary>
    private const string TestDatabaseName = "WmsDb_Test";

    /// <summary>
    /// 在**任何宿主被创建之前**把连接串写进进程环境变量。
    ///
    /// 为什么不能用 ConfigureWebHost + ConfigureAppConfiguration？
    /// 本项目是 minimal hosting（WebApplication.CreateBuilder），Program.cs 在
    /// builder.Build() 之前就读了 ConnectionStrings:WmsDb。工厂注入的配置源
    /// 生效得太晚，Program 已经拿到 appsettings.json 里的开发库连接串 ——
    /// 结果是"配置看着改对了，实际写进了开发库"（本轮真实踩到：Material 10→25）。
    /// 环境变量是 CreateBuilder 默认就加载的源，且早于任何配置读取，才可靠。
    /// </summary>
    static WmsApiFactory()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__WmsDb", TestConnectionString.Value);

        // 后台任务不能在测试库上跑：否则 57 条 API 用例执行期间可能被每日维护改库，
        // 出现"随机红、重跑又绿"。测试直接调 runner 验证逻辑，不走调度。
        Environment.SetEnvironmentVariable("Maintenance__Enabled", "false");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        // 测试需要按 TraceId 检查日志作用域；provider 只写内存队列，不碰全局静态日志状态。
        builder.ConfigureLogging(logging => logging.AddProvider(TestLogSink.Provider));
    }

    /// <summary>
    /// 连上之后核对"到底连的是哪个库"。
    ///
    /// 不信任配置、直接问数据库 DB_NAME()：这类错误的可怕之处是**测试全绿**，
    /// 只是数据写错了地方。宁可每次建客户端多一次往返，也不要沉默地写脏开发库。
    /// </summary>
    private void EnsureConnectedToTestDatabase()
    {
        var connectionString = Services.GetRequiredService<IConfiguration>()
            .GetConnectionString("WmsDb")
            ?? throw new InvalidOperationException("配置里没有 ConnectionStrings:WmsDb。");

        using var connection = new SqlConnection(connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DB_NAME()";
        var actual = command.ExecuteScalar() as string ?? "(unknown)";

        if (!string.Equals(actual, TestDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"测试宿主连到了 [{actual}]，不是 [{TestDatabaseName}]。拒绝继续，避免写脏开发库。");
        }

        // 测试令牌固定 employee_id=1。用例会动态新建库区，这里每次建客户端都把
        // 员工 1 补绑到当前所有库区，避免"数据权限正确过滤掉新库区"导致用例假失败。
        using var bind = connection.CreateCommand();
        bind.CommandText = """
            INSERT dbo.EmployeeZone (EmployeeId, ZoneId)
            SELECT 1, z.Id
            FROM dbo.Zone z
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.EmployeeZone ez
                WHERE ez.EmployeeId = 1 AND ez.ZoneId = z.Id);
            """;
        bind.ExecuteNonQuery();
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
    public HttpClient CreateClientWithPermissions(params string[] permissions) =>
        CreateClientCore(employeeId: 1L, permissions);

    /// <summary>已登录、有权限，但**没有绑定员工**的客户端（用来验证操作人取自令牌）。</summary>
    public HttpClient CreateClientWithoutEmployee(params string[] permissions) =>
        CreateClientCore(employeeId: null, permissions);

    private HttpClient CreateClientCore(long? employeeId, string[] permissions)
    {
        EnsureConnectedToTestDatabase();

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", IssueToken(permissions, employeeId));
        return client;
    }

    /// <summary>
    /// 按生产实现的同一套参数签发 JWT（HS256 + sub/uid/perm）。
    /// 声明口径必须与 <c>JwtTokenIssuer</c> 保持一致，否则测出来的 401/403 是无意义的。
    /// </summary>
    private string IssueToken(IReadOnlyCollection<string> permissions, long? employeeId)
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

        // 生产令牌会带 employee_id（领取任务的操作人来源），测试令牌必须一致，
        // 否则测出来的行为与线上不同
        if (employeeId is long id)
        {
            claims.Add(new Claim("employee_id", id.ToString()));
        }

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
