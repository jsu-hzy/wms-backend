using Wms.Domain.Common;
using Wms.Domain.Inbound;

namespace Wms.Domain.Tests.Inbound;

/// <summary>
/// 收货单状态机与数量规则的测试。
///
/// 这组测试的核心是"单据状态由行状态推导"：
/// 单状态如果可以被外部直接赋值，看板上就会长期出现
/// "已收货但还有一行没点收"这种没人再相信的状态。
/// </summary>
public sealed class ReceiptOrderTests
{
    private static ReceiptOrder NewOrder() => ReceiptOrder.Create(
        receiptNo: "RC20261117000001",
        warehouseId: 1,
        sourceType: ReceiptSourceType.Purchase,
        supplierId: 1);

    private static ReceiptOrder NewOrderWithTwoLines()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(100m));
        order.AddLine(materialId: 2, unitCode: "PCS", expectedQuantity: Quantity.Of(50m));

        return order;
    }

    [Fact]
    public void 采购收货缺供应商应被拒绝()
    {
        var exception = Assert.Throws<DomainException>(() => ReceiptOrder.Create(
            receiptNo: "RC-1",
            warehouseId: 1,
            sourceType: ReceiptSourceType.Purchase,
            supplierId: null));

        Assert.Contains("供应商", exception.Message);
    }

    [Fact]
    public void 生产入库不需要供应商()
    {
        var order = ReceiptOrder.Create(
            receiptNo: "RC-2",
            warehouseId: 1,
            sourceType: ReceiptSourceType.Production);

        Assert.Null(order.SupplierId);
        Assert.Equal(ReceiptOrderStatus.WaitReceive, order.Status);
    }

    [Fact]
    public void 加行应汇总应收数量并按序编号()
    {
        var order = NewOrderWithTwoLines();

        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(150m, order.TotalExpectedQty.Value);
        Assert.Equal([1, 2], order.Lines.Select(line => line.LineNumber).ToArray());
    }

    [Fact]
    public void 全部行点收后单据应变为已收货()
    {
        var order = NewOrderWithTwoLines();

        order.ReceiveLine(1, Quantity.Of(100m), Quantity.Zero, batchNo: "B001");
        Assert.Equal(ReceiptOrderStatus.WaitReceive, order.Status);

        order.ReceiveLine(2, Quantity.Of(48m), Quantity.Of(2m));

        Assert.Equal(ReceiptOrderStatus.Received, order.Status);
        Assert.NotNull(order.ActualArrivalAt);
        Assert.Equal(48m, order.GetLine(2).ReceivedQuantity.Value);
        Assert.Equal(2m, order.GetLine(2).RejectedQuantity.Value);
    }

    [Fact]
    public void 实收加拒收超过应收一点五倍应被拒绝()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(100m));

        // 100 × 1.5 = 150，收到 160 说明点数或单据一定有一个错了
        Assert.Throws<DomainException>(() =>
            order.ReceiveLine(1, Quantity.Of(160m), Quantity.Zero));
    }

    [Fact]
    public void 有效期早于生产日期应被拒绝()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(10m));

        Assert.Throws<DomainException>(() => order.ReceiveLine(
            1,
            Quantity.Of(10m),
            Quantity.Zero,
            batchNo: "B1",
            productionDate: new DateOnly(2026, 11, 1),
            expiryDate: new DateOnly(2026, 10, 1)));
    }

    [Fact]
    public void 质检合格加不合格必须等于待检数量()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(100m));
        order.ReceiveLine(1, Quantity.Of(90m), Quantity.Of(10m));
        order.StartInspection(1);

        // 待检 = 实收 90 - 拒收 10 = 80，报 70 + 5 会丢 5 个单位的去向
        Assert.Throws<DomainException>(() =>
            order.SubmitInspection(1, Quantity.Of(70m), Quantity.Of(5m)));

        order.SubmitInspection(1, Quantity.Of(75m), Quantity.Of(5m));

        // 75 合格 + 5 不合格：整行不能再二选一，
        // 必须能同时表达"还有 75 要上架"和"5 要退"，否则上架环节必然错一边
        var line = order.GetLine(1);
        Assert.Equal(ReceiptLineStatus.PartiallyQualified, line.Status);
        Assert.Equal(75m, line.QualifiedQuantity.Value);
        Assert.Equal(5m, line.UnqualifiedQuantity.Value);
        Assert.Equal(75m, line.PutawayQuantity.Value);
    }

    [Fact]
    public void 全部行合格并上架后单据应完成()
    {
        var order = NewOrderWithTwoLines();

        order.ReceiveLine(1, Quantity.Of(100m), Quantity.Zero);
        order.ReceiveLine(2, Quantity.Of(50m), Quantity.Zero);

        order.StartInspection(1);
        order.SubmitInspection(1, Quantity.Of(100m), Quantity.Zero);
        order.StartInspection(2);
        order.SubmitInspection(2, Quantity.Of(50m), Quantity.Zero);

        order.MarkLinePutaway(1);
        Assert.Equal(ReceiptOrderStatus.Inspecting, order.Status);

        order.MarkLinePutaway(2);
        Assert.Equal(ReceiptOrderStatus.Completed, order.Status);
    }

    [Fact]
    public void 质检不合格的行不能上架()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(10m));
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Zero);
        order.StartInspection(1);
        order.SubmitInspection(1, Quantity.Zero, Quantity.Of(10m));

        // 不合格品上架等于把不良品混进可用库存
        Assert.Throws<DomainException>(() => order.MarkLinePutaway(1));
    }

    [Fact]
    public void 已收货的单据不能取消()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(10m));
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Zero);

        Assert.Throws<DomainException>(() => order.Cancel());
    }

    [Fact]
    public void 待收货的单据可以取消()
    {
        var order = NewOrder();

        order.Cancel();

        Assert.Equal(ReceiptOrderStatus.Cancelled, order.Status);
    }

    [Fact]
    public void 已收货后不能再加行()
    {
        var order = NewOrder();
        order.AddLine(materialId: 1, unitCode: "KG", expectedQuantity: Quantity.Of(10m));
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Zero);

        Assert.Throws<DomainException>(() =>
            order.AddLine(materialId: 2, unitCode: "PCS", expectedQuantity: Quantity.Of(5m)));
    }
}
