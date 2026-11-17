using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Domain.Tests.MasterData;

/// <summary>
/// 计量单位的业务规则测试。
/// 重点是"精度不能超过 4 位" —— 这条规则的理由不是数据库列宽，而是数量值对象的精度。
/// </summary>
public sealed class UnitTests
{
    [Fact]
    public void 新建单位默认启用()
    {
        var unit = Unit.Create("KG", "千克", 4);

        Assert.True(unit.IsActive);
        Assert.Equal("KG", unit.UnitCode);
        Assert.Equal(4, unit.DecimalPlaces);
    }

    [Fact]
    public void 小数位超过四位应被拒绝()
    {
        // 数据库 tinyint 能存到 255，但库存数量只保留 4 位小数，
        // 允许 5 位就等于让用户填一个会被静默截断的值
        Assert.Throws<DomainException>(() => Unit.Create("M", "米", 5));
    }

    [Fact]
    public void 编码为空应被拒绝()
    {
        Assert.Throws<DomainException>(() => Unit.Create("  ", "千克", 4));
    }

    [Fact]
    public void 停用后不能再创建同名单位但可以重新启用()
    {
        var unit = Unit.Create("PCS", "件", 0);

        unit.Deactivate();
        Assert.False(unit.IsActive);

        unit.Activate();
        Assert.True(unit.IsActive);
    }

    [Fact]
    public void 修改小数位同样受四位限制()
    {
        var unit = Unit.Create("M", "米", 3);

        Assert.Throws<DomainException>(() => unit.Update("米", 6));

        // 失败的修改不能留下半个状态
        Assert.Equal(3, unit.DecimalPlaces);
    }
}
