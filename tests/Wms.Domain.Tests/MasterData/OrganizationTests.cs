using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Domain.Tests.MasterData;

/// <summary>
/// 仓库 / 库区 / 货位的业务规则测试。
///
/// 三者共同的模式是"编码与归属不可改"：货位是库存的物理落点，
/// 允许改所属库区，就等于让货凭空从 A 区跑到 B 区，盘点时无法解释。
/// </summary>
public sealed class OrganizationTests
{
    [Fact]
    public void 新建仓库默认启用且虚拟标记可设()
    {
        var virtualWarehouse = Warehouse.Create("WH-TRANSIT", "在途虚拟仓", isVirtual: true);

        Assert.True(virtualWarehouse.IsVirtual);
        Assert.True(virtualWarehouse.IsActive);
    }

    [Fact]
    public void 仓库编码为空应被拒绝()
    {
        Assert.Throws<DomainException>(() => Warehouse.Create("  ", "空编码仓", isVirtual: false));
    }

    [Fact]
    public void 库区类型非法应被拒绝()
    {
        // (ZoneType)7 是强转出来的非法值，编译器不拦，只有在领域层才能挡住
        Assert.Throws<DomainException>(() =>
            Zone.Create("Z-X", "测试库区", warehouseId: 1, zoneType: (ZoneType)7));
    }

    [Fact]
    public void 库区必须归属仓库()
    {
        Assert.Throws<DomainException>(() =>
            Zone.Create("Z-X", "测试库区", warehouseId: 0, zoneType: ZoneType.Storage));
    }

    [Fact]
    public void 货位拣货顺序不能为负()
    {
        Assert.Throws<DomainException>(() => Location.Create(
            locationCode: "A-01-01-01",
            zoneId: 1,
            maxCapacity: Quantity.Of(1000m),
            pickSequence: -1));
    }

    [Fact]
    public void 货位容量为零表示不限且允许创建()
    {
        var location = Location.Create(
            locationCode: "A-01-01-02",
            zoneId: 1,
            maxCapacity: Quantity.Zero);

        Assert.True(location.MaxCapacity.IsZero);
        Assert.True(location.IsMixAllowed);
        Assert.True(location.IsActive);
    }

    [Fact]
    public void 修改货位后容量与顺序应生效()
    {
        var location = Location.Create("A-01-01-03", 1, Quantity.Of(100m), pickSequence: 10);

        location.Update(Quantity.Of(500m), isMixAllowed: false, pickSequence: 20);

        Assert.Equal(500m, location.MaxCapacity.Value);
        Assert.False(location.IsMixAllowed);
        Assert.Equal(20, location.PickSequence);
    }
}
