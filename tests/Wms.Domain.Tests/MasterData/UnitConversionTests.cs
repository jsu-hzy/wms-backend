using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Domain.Tests.MasterData;

/// <summary>
/// 单位换算规则的测试。
///
/// 换算率是"乘一次就扩散到所有库存数字"的字段：
/// 录错一位小数，几万条流水的数量全部偏移，而且不会报错。
/// 所以这三条边界必须挡住：正数、不同单位、六位精度。
/// </summary>
public sealed class UnitConversionTests
{
    [Fact]
    public void 新建换算规则成功()
    {
        var conversion = UnitConversion.Create(materialId: 1, "PLT", "PKG", 50m);

        Assert.Equal("PLT", conversion.FromUnitCode);
        Assert.Equal("PKG", conversion.ToUnitCode);
        Assert.Equal(50m, conversion.Factor);
    }

    [Fact]
    public void 换算率为零或负数应被拒绝()
    {
        Assert.Throws<DomainException>(() => UnitConversion.Create(1, "PLT", "PKG", 0m));
        Assert.Throws<DomainException>(() => UnitConversion.Create(1, "PLT", "PKG", -1m));
    }

    [Fact]
    public void 源单位与目标单位相同应被拒绝()
    {
        Assert.Throws<DomainException>(() => UnitConversion.Create(1, "KG", "kg", 1m));
    }

    [Fact]
    public void 换算率超过六位小数应被拒绝()
    {
        Assert.Throws<DomainException>(() => UnitConversion.Create(1, "PLT", "PKG", 1.1234567m));
    }

    [Fact]
    public void 修改换算率应生效且同样受精度限制()
    {
        var conversion = UnitConversion.Create(1, "PLT", "PKG", 50m);

        conversion.UpdateFactor(48.5m);
        Assert.Equal(48.5m, conversion.Factor);

        Assert.Throws<DomainException>(() => conversion.UpdateFactor(1.1234567m));
        Assert.Equal(48.5m, conversion.Factor);
    }

    [Fact]
    public void 物料Id非法应被拒绝()
    {
        Assert.Throws<DomainException>(() => UnitConversion.Create(0, "PLT", "PKG", 50m));
    }
}
