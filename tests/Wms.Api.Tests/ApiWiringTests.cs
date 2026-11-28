using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wms.Application.Common;
using Wms.Domain.Common;
using Wms.Infrastructure.Persistence.Inbound;

namespace Wms.Api.Tests;

/// <summary>
/// 接线证据测试（B1）。
///
/// 为什么单独一组？因为 B1 新增的实体与单号生成器**还没有任何业务用例调用**，
/// 如果没有这组测试，"表映射写错""列名对不上""取号 SQL 跑不通"这三类问题
/// 会一直潜伏到 B3 接用例时才爆，届时很难判断是业务逻辑错还是映射错。
/// 这里只做两件事：让 EF 真的生成一次 SELECT、让取号真的跑一次。
/// </summary>
public sealed class ApiWiringTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    [Fact]
    public async Task 质检单与拒收单的映射应能生成可执行SQL()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InboundDbContext>();

        // 表里没有数据也要查：这一步会真的拼出 SELECT 并交给 SQL Server。
        // 列名写错（例如领域属性 Result 与数据库列 InspectionResult 没对上）、
        // 列不存在、类型不匹配，都会在这里立刻暴露。
        await db.InspectionOrders.AsNoTracking().Take(1).ToListAsync();
        await db.RejectOrders.AsNoTracking().Take(1).ToListAsync();
    }

    [Fact]
    public async Task 单号生成器应按规则递增且格式正确()
    {
        using var scope = factory.Services.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<INumberGenerator>();

        var first = await generator.NextAsync("RECEIPT", CancellationToken.None);
        var second = await generator.NextAsync("RECEIPT", CancellationToken.None);

        // RC + yyyyMMdd + 6 位流水
        Assert.Matches(@"^RC\d{14}$", first);
        Assert.Matches(@"^RC\d{14}$", second);
        Assert.NotEqual(first, second);

        var firstSeq = long.Parse(first[^6..]);
        var secondSeq = long.Parse(second[^6..]);
        Assert.Equal(firstSeq + 1, secondSeq);
    }

    [Fact]
    public async Task 未配置的单号规则应报业务异常而不是返回兜底号()
    {
        using var scope = factory.Services.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<INumberGenerator>();

        var exception = await Assert.ThrowsAsync<DomainException>(
            () => generator.NextAsync("NOT-EXISTS", CancellationToken.None));

        Assert.Contains("未配置", exception.Message);
    }
}
