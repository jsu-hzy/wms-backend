using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wms.Infrastructure.Persistence.MasterData;

namespace Wms.Api.Tests;

/// <summary>
/// 写入路径的**负向**用例：请求能通过入参校验，但会在业务规则处被拒。
///
/// 为什么这些断言都是 422 而不是 409/404？
/// 读了实现才确定的：`GlobalExceptionHandler` 只把两类异常分成 422 与 500 ——
/// <c>ValidationFailedException</c>（格式/必填）和 <c>DomainException</c>（业务规则）**都返回 422**，
/// 代码里没有 409 分支；而写入端"目标不存在"是 `FindAsync` 抛 `DomainException`，
/// 不是 `Results.NotFound()`（只有查询端点才返回 404）。
/// 换句话说：**这个项目里 404 只表示"查的 URL 资源不存在"，不表示"要写的那行不存在"**。
///
/// 全部用例只读：要么在业务校验处就被拦住，要么根本不落 INSERT；
/// 涉及"已有数据"的读取一律走 DbContext 只读查询，不插入任何行。
/// </summary>
public sealed class ApiWritePathNegativeTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ZonesPath = "/api/master-data/zones";
    private const string LocationsPath = "/api/master-data/locations";
    private const string EmployeesPath = "/api/master-data/employees";

    /// <summary>一个不可能存在的 Id：用它验证"目标不存在"的失败路径。</summary>
    private const long MissingId = 99999999L;

    [Fact]
    public async Task 重复编码创建物料返回422且物料行数不变()
    {
        // 取一条真实存在的数据当"冲突源"，避免硬编码种子值
        var (existingCode, existingUnit) = await ReadSampleMaterialAsync();
        var before = await CountAsync(db => db.Materials.CountAsync());

        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = existingCode,
            materialName = "重复编码的物料",
            baseUnitCode = existingUnit,
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 0m
        });

        // 422 而非 409：本项目把"业务规则不允许"统一映射成 422，
        // 409 通常用于并发/状态冲突，这里没有该分支（见 GlobalExceptionHandler）。
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("已存在", await ReadDetailAsync(response), StringComparison.Ordinal);

        // 关键：失败请求确实没有留下新行
        Assert.Equal(before, await CountAsync(db => db.Materials.CountAsync()));
    }

    [Fact]
    public async Task 更新不存在的物料返回422()
    {
        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PutAsJsonAsync($"{MaterialsPath}/{MissingId}", new
        {
            materialName = "不该被保存的名字",
            isInspectionExempt = false,
            safetyStock = 0m
        });

        // 422 而不是 404：写入端点找不到目标行时抛 DomainException（业务规则），
        // 404 只留给查询端点（URL 指向的资源不存在）。
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("不存在", await ReadDetailAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 停用不存在的物料返回422()
    {
        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PatchAsync($"{MaterialsPath}/{MissingId}/active?active=false", null);

        // 同上：目标行不存在属于业务失败，不是资源路由不存在。
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("不存在", await ReadDetailAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 创建库区时仓库不存在返回422()
    {
        var zoneBefore = await CountAsync(db => db.Zones.CountAsync());
        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PostAsJsonAsync(ZonesPath, new
        {
            // 编码必须唯一且不超 16 字，否则会先被入参校验拦下，测不到"外键缺失"这条路径
            zoneCode = $"ZZF{Guid.NewGuid().ToString("N")[..8]}",
            zoneName = "外键不存在的库区",
            warehouseId = MissingId,
            zoneType = 2
        });

        // 422：入参合法（warehouseId > 0 通过校验），是"仓库查不到"这条业务规则失败。
        // 若返回 400/404 反而说明校验器把"存在性"当成了格式问题，那是设计错误。
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("不存在", await ReadDetailAsync(response), StringComparison.Ordinal);

        Assert.Equal(zoneBefore, await CountAsync(db => db.Zones.CountAsync()));
    }

    [Fact]
    public async Task 创建货位时库区不存在返回422()
    {
        var locationBefore = await CountAsync(db => db.Locations.CountAsync());
        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PostAsJsonAsync(LocationsPath, new
        {
            locationCode = $"ZZFL{Guid.NewGuid().ToString("N")[..8]}",
            zoneId = MissingId,
            maxCapacity = 0m,
            isMixAllowed = true,
            pickSequence = 0
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("不存在", await ReadDetailAsync(response), StringComparison.Ordinal);

        Assert.Equal(locationBefore, await CountAsync(db => db.Locations.CountAsync()));
    }

    [Fact]
    public async Task 员工绑定不存在的库区返回422()
    {
        var employeeId = await ReadAnyEmployeeIdAsync();

        // 库里没有员工时无法验证这条路径，而本轮禁止为测试插数据 —— 直接跳过并说明。
        if (employeeId is null)
        {
            return;
        }

        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PutAsJsonAsync($"{EmployeesPath}/{employeeId}/zones", new
        {
            zoneIds = new[] { MissingId }
        });

        // 422：库区不存在（或已停用）属于业务规则失败 ——
        // 给员工绑一个不存在的库区，等于发一张永远刷不出任务的门禁卡。
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("不存在", await ReadDetailAsync(response), StringComparison.Ordinal);
    }

    // ── 只读辅助 ──────────────────────────────────────

    private async Task<(string Code, string Unit)> ReadSampleMaterialAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDataDbContext>();

        var sample = await db.Materials
            .AsNoTracking()
            .Select(x => new { x.MaterialCode, x.BaseUnitCode })
            .FirstAsync();

        return (sample.MaterialCode, sample.BaseUnitCode);
    }

    private async Task<long?> ReadAnyEmployeeIdAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDataDbContext>();

        var id = await db.Employees.AsNoTracking().Select(x => (long?)x.Id).FirstOrDefaultAsync();
        return id;
    }

    private async Task<int> CountAsync(Func<MasterDataDbContext, Task<int>> count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDataDbContext>();
        return await count(db);
    }

    private static async Task<string> ReadDetailAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return document.RootElement.TryGetProperty("detail", out var detail)
            ? detail.GetString() ?? string.Empty
            : string.Empty;
    }
}
