using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wms.Api.Security;

namespace Wms.Api.Tests;

/// <summary>
/// API 层的鉴权与校验回归。
///
/// 本轮**只覆盖不写库的用例**（401 / 403 / 404 / 422）。
/// 为什么这么划：这些路径要么在授权中间件就短路，要么在 FluentValidation 就被拦下，
/// 全程不碰数据库；写入类用例需要数据隔离方案（事务回滚或独立库），留到后续单独一轮。
///
/// 断言口径：看状态码 + 关键响应字段，不看中文提示文案 ——
/// 文案会改，状态码和字段名是契约。
/// </summary>
public sealed class ApiAuthAndValidationTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";

    [Fact]
    public async Task 未带令牌访问受保护资源返回401()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync(MaterialsPath);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task 带令牌查询不存在的物料返回404()
    {
        var client = factory.CreateClientWithPermissions("masterdata.view");

        var response = await client.GetAsync($"{MaterialsPath}/99999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task 非法物料返回422且带字段级错误()
    {
        var client = factory.CreateClientWithPermissions("masterdata.write");

        // 编码与名称都为空：必被 CreateMaterialRequestValidator 拦下，
        // 校验发生在命令执行之前，因此不会产生任何 INSERT。
        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = string.Empty,
            materialName = string.Empty,
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = false,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.True(root.TryGetProperty("errors", out var errors), "422 响应必须带字段级 errors。");
        Assert.Equal(JsonValueKind.Object, errors.ValueKind);
        Assert.NotEmpty(errors.EnumerateObject());

        // 错误要能定位到字段（键是属性名），否则前端无法把提示挂到输入框下面
        var keys = errors.EnumerateObject().Select(property => property.Name).ToList();
        Assert.Contains(keys, key => key.Equals("materialCode", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task 有令牌但缺少权限点写操作返回403()
    {
        // 已登录（令牌有效）但只有出库权限：写主数据必须 403 而不是 401 —— 两者含义不同，
        // 401 是"没登录"，403 是"登录了但没资格"。
        var client = factory.CreateClientWithPermissions("outbound.pick.claim");

        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = $"ZZ-FORBIDDEN-{Guid.NewGuid():N}",
            materialName = "不应被创建的物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // B4-c：下面几组用不存在的 Id（1）也安全——授权中间件在端点之前短路，
    // 根本不会走到查库/业务校验。因此断言 403 只证明"权限没给够"，不依赖任何种子数据。

    [Theory]
    [InlineData("/api/inbound/receipts/1/lines/inspect")]
    [InlineData("/api/inbound/receipts/1/lines/1/inspect-start")]
    [InlineData("/api/inbound/rejections/1/handle")]
    public async Task 只有收货权限_质检与拒收处置返回403(string path)
    {
        var client = factory.CreateClientWithPermissions("inbound.receive");

        var response = await client.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task 只有收货权限_上架返回403()
    {
        var client = factory.CreateClientWithPermissions("inbound.receive");

        var response = await client.PostAsync("/api/inbound/receipts/1/lines/1/putaway", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/outbound/pick-tasks/1/scan?quantity=1")]
    [InlineData("/api/outbound/pick-tasks/1/submit")]
    public async Task 只有领取权限_拣货扫码与提交返回403(string path)
    {
        var client = factory.CreateClientWithPermissions("outbound.pick.claim");

        var response = await client.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task 有领取与提交权限_发货仍返回403()
    {
        var client = factory.CreateClientWithPermissions("outbound.pick.claim", "outbound.pick.submit");

        var response = await client.PostAsync("/api/outbound/requisitions/1/ship", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void 生产环境使用开发默认JWT密钥时拒绝启动()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => JwtOptions.EnsureSafeForEnvironment("Production", JwtOptions.DevelopmentKey));

        Assert.Contains("默认 JWT 密钥", error.Message);
    }

    [Fact]
    public void 开发与测试环境允许开发默认JWT密钥()
    {
        JwtOptions.EnsureSafeForEnvironment("Development", JwtOptions.DevelopmentKey);
        JwtOptions.EnsureSafeForEnvironment("Test", JwtOptions.DevelopmentKey);
    }
}
