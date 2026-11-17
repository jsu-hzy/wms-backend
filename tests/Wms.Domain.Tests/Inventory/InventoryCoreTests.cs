using Wms.Domain.Common;
using Wms.Domain.Inventory;

namespace Wms.Domain.Tests.Inventory;

/// <summary>
/// 标签与库存流水的规则测试。
///
/// 这两张表是"账实相符"的地基：
/// 标签决定"这堆货是什么"，流水决定"它是怎么变成现在这样的"。
/// 地基上的规则一旦被破坏，后面所有报表都是错的，且查不出原因。
/// </summary>
public sealed class InventoryCoreTests
{
    private static Label NewLabel() => Label.Create(
        labelCode: "LPN-0001",
        materialId: 1,
        unitCode: "KG",
        initialQuantity: Quantity.Of(100m),
        sourceType: LabelSourceType.Purchase,
        batchNo: "B001",
        productionDate: new DateOnly(2026, 11, 1),
        expiryDate: new DateOnly(2027, 11, 1));

    [Fact]
    public void 标签初始数量必须大于零()
    {
        Assert.Throws<DomainException>(() => Label.Create(
            labelCode: "LPN-X",
            materialId: 1,
            unitCode: "KG",
            initialQuantity: Quantity.Zero,
            sourceType: LabelSourceType.Purchase));
    }

    [Fact]
    public void 标签有效期必须晚于生产日期()
    {
        // 这类脏数据一旦进库，FEFO 排序会全乱：先拣的不再是先过期的
        Assert.Throws<DomainException>(() => Label.Create(
            labelCode: "LPN-Y",
            materialId: 1,
            unitCode: "KG",
            initialQuantity: Quantity.Of(10m),
            sourceType: LabelSourceType.Purchase,
            productionDate: new DateOnly(2026, 11, 1),
            expiryDate: new DateOnly(2026, 10, 1)));
    }

    [Fact]
    public void 标签作废后状态为作废()
    {
        var label = NewLabel();

        label.Void();

        Assert.Equal(LabelStatus.Voided, label.LabelStatus);
    }

    [Fact]
    public void 流水增量为零应被拒绝()
    {
        // 没发生变动还记一条流水，只会污染追溯链路
        Assert.Throws<DomainException>(() => InventoryTransaction.Create(
            labelId: 1,
            materialId: 1,
            warehouseId: 1,
            zoneId: 2,
            locationId: 3,
            moveType: StockMoveType.Putaway,
            quantityDelta: 0m,
            beforeOnHand: 100m,
            sourceType: 1,
            sourceNo: "RC-1"));
    }

    [Fact]
    public void 流水前后数量必须自洽()
    {
        var transaction = InventoryTransaction.Create(
            labelId: 1,
            materialId: 1,
            warehouseId: 1,
            zoneId: 2,
            locationId: 3,
            moveType: StockMoveType.Putaway,
            quantityDelta: 100m,
            beforeOnHand: 0m,
            sourceType: 1,
            sourceNo: "RC-1");

        Assert.Equal(0m, transaction.BeforeOnHand);
        Assert.Equal(100m, transaction.AfterOnHand);
    }

    [Fact]
    public void 流水导致负库存应被拒绝()
    {
        // 负库存一定是逻辑错误，不是业务事实
        Assert.Throws<DomainException>(() => InventoryTransaction.Create(
            labelId: 1,
            materialId: 1,
            warehouseId: 1,
            zoneId: 2,
            locationId: 3,
            moveType: StockMoveType.PickOut,
            quantityDelta: -30m,
            beforeOnHand: 10m,
            sourceType: 2,
            sourceNo: "PK-1"));
    }

    [Fact]
    public void 流水必须记录来源单号()
    {
        // 没有来源单号，账实不符时无法回答"是谁动的手"
        Assert.Throws<DomainException>(() => InventoryTransaction.Create(
            labelId: 1,
            materialId: 1,
            warehouseId: 1,
            zoneId: 2,
            locationId: 3,
            moveType: StockMoveType.Putaway,
            quantityDelta: 5m,
            beforeOnHand: 0m,
            sourceType: 1,
            sourceNo: "  "));
    }

    [Fact]
    public void 库存必须挂在标签上()
    {
        // 本项目不允许"无标签库存"：没有标签就无法追溯这批货从哪来
        Assert.Throws<DomainException>(() => InventoryBalance.Create(
            labelId: 0,
            materialId: 1,
            warehouseId: 1,
            zoneId: 2,
            locationId: 3));
    }
}
