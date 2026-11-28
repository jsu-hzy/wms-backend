using Wms.Domain.Common;
using Wms.Domain.Inbound;

namespace Wms.Domain.Tests.Inbound;

/// <summary>
/// 质检数量拆分、质检单与拒收单的规则测试（B1 新增）。
///
/// 这组测试对应的三个历史缺陷：
///   R03 质检结果不回写库存（数量根本没有落下来，谈不上回写）
///   R04 部分不合格导致整行报废（合格品无法上架）
///   R14 允许拒收大于实收（行会卡死在无法质检的状态）
/// 所以这里断言的重点不是"状态对不对"，而是"数量能不能拆开、能不能算清"。
/// </summary>
public sealed class InspectionAndRejectOrderTests
{
    private static ReceiptOrder NewOrder(decimal expected = 10m)
    {
        var order = ReceiptOrder.Create(
            receiptNo: "RC20261128000001",
            warehouseId: 1,
            sourceType: ReceiptSourceType.Purchase,
            supplierId: 1);

        order.AddLine(materialId: 1, unitCode: "PCS", expectedQuantity: Quantity.Of(expected));
        return order;
    }

    // ── 收货行的数量拆分 ──────────────────────────────────────────────

    [Fact]
    public void 部分合格应记录两个数量而不是整行判死()
    {
        var order = NewOrder();
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Zero);
        order.StartInspection(1);
        order.SubmitInspection(1, Quantity.Of(8m), Quantity.Of(2m));

        var line = order.GetLine(1);

        Assert.Equal(ReceiptLineStatus.PartiallyQualified, line.Status);
        Assert.Equal(8m, line.QualifiedQuantity.Value);
        Assert.Equal(2m, line.UnqualifiedQuantity.Value);
        Assert.Equal(10m, line.PendingInspectionQuantity.Value);
    }

    [Fact]
    public void 部分合格的行可以上架且只上架合格数量()
    {
        var order = NewOrder();
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Zero);
        order.StartInspection(1);
        order.SubmitInspection(1, Quantity.Of(8m), Quantity.Of(2m));

        order.MarkLinePutaway(1);

        var line = order.GetLine(1);
        Assert.Equal(ReceiptLineStatus.Putaway, line.Status);

        // 上架量必须读 PutawayQuantity（= 合格量），
        // 若读"实收 − 拒收"就会把 2 件不良品一起算进可用库存
        Assert.Equal(8m, line.PutawayQuantity.Value);
    }

    [Fact]
    public void 拒收数量大于实收应被拒绝()
    {
        var order = NewOrder();

        // 只到 5 件却说拒收 6 件：点数录错了。
        // 放过去会让待检量变成负数，之后质检永远凑不平，整行卡死。
        var exception = Assert.Throws<DomainException>(() =>
            order.ReceiveLine(1, Quantity.Of(5m), Quantity.Of(6m)));

        Assert.Contains("拒收", exception.Message);
    }

    [Fact]
    public void 实收全部拒收应直接进入全拒收终态()
    {
        var order = NewOrder();
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Of(10m));

        var line = order.GetLine(1);
        Assert.Equal(ReceiptLineStatus.Rejected, line.Status);
        Assert.True(line.IsFinal);
    }

    [Fact]
    public void 全拒收的单据在点收后即完成()
    {
        var order = NewOrder();
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Of(10m));

        // 没有可检、可上架的货，单据不该永远挂在「已收货」上
        Assert.Equal(ReceiptOrderStatus.Completed, order.Status);
    }

    [Fact]
    public void 全拒收的行不允许提交质检结果()
    {
        var order = NewOrder();
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Of(10m));

        Assert.Throws<DomainException>(() =>
            order.SubmitInspection(1, Quantity.Zero, Quantity.Of(10m)));
    }

    [Fact]
    public void 全拒收的行不允许上架()
    {
        var order = NewOrder();
        order.ReceiveLine(1, Quantity.Of(10m), Quantity.Of(10m));

        Assert.Throws<DomainException>(() => order.MarkLinePutaway(1));
    }

    // ── 质检单 ────────────────────────────────────────────────────────

    [Fact]
    public void 质检单的合格加不合格必须等于检验数量()
    {
        var inspection = InspectionOrder.Create("QC20261128000001", 1, 1, Quantity.Of(10m));

        Assert.Throws<DomainException>(() =>
            inspection.Complete(Quantity.Of(8m), Quantity.Of(3m), inspectorId: 1, inspectedAt: DateTime.Now));

        inspection.Complete(Quantity.Of(8m), Quantity.Of(2m), inspectorId: 1, inspectedAt: DateTime.Now);

        Assert.Equal(InspectionResult.Unqualified, inspection.Result);
        Assert.Equal(8m, inspection.QualifiedQuantity.Value);
        Assert.Equal(2m, inspection.UnqualifiedQuantity.Value);
    }

    [Fact]
    public void 质检单不能重复出结果()
    {
        var inspection = InspectionOrder.Create("QC20261128000002", 1, 1, Quantity.Of(10m));
        inspection.Complete(Quantity.Of(10m), Quantity.Zero, inspectorId: 1, inspectedAt: DateTime.Now);

        Assert.Throws<DomainException>(() =>
            inspection.Complete(Quantity.Of(10m), Quantity.Zero, inspectorId: 1, inspectedAt: DateTime.Now));
    }

    [Fact]
    public void 让步接收必须记录审批人()
    {
        var inspection = InspectionOrder.Create("QC20261128000003", 1, 1, Quantity.Of(10m));
        inspection.Complete(Quantity.Zero, Quantity.Of(10m), inspectorId: 1, inspectedAt: DateTime.Now);

        Assert.Throws<DomainException>(() =>
            inspection.ApproveConcession("   ", DateTime.Now));

        inspection.ApproveConcession("qa.lead", DateTime.Now);

        Assert.Equal(InspectionResult.Concession, inspection.Result);
        Assert.Equal("qa.lead", inspection.ConcessionApprovedBy);

        // 让步接收 = 全部放行，否则"批了但货还不能用"等于没批
        Assert.Equal(10m, inspection.ReleasableQuantity.Value);
    }

    [Fact]
    public void 合格品不能走让步接收()
    {
        var inspection = InspectionOrder.Create("QC20261128000004", 1, 1, Quantity.Of(10m));
        inspection.Complete(Quantity.Of(10m), Quantity.Zero, inspectorId: 1, inspectedAt: DateTime.Now);

        Assert.Throws<DomainException>(() =>
            inspection.ApproveConcession("qa.lead", DateTime.Now));
    }

    [Fact]
    public void 检验数量必须大于零()
    {
        Assert.Throws<DomainException>(() =>
            InspectionOrder.Create("QC20261128000005", 1, 1, Quantity.Zero));
    }

    // ── 拒收单 ────────────────────────────────────────────────────────

    [Fact]
    public void 拒收单必须填写原因()
    {
        Assert.Throws<DomainException>(() => RejectOrder.Create(
            rejectNo: "RJ202611280001",
            receiptOrderId: 1,
            receiptOrderLineId: 1,
            materialId: 1,
            rejectQuantity: Quantity.Of(2m),
            unitCode: "PCS",
            rejectReason: "  "));
    }

    [Fact]
    public void 拒收单处置后不能重复处置()
    {
        var reject = RejectOrder.Create(
            "RJ202611280002", 1, 1, 1, Quantity.Of(2m), "PCS", "外观破损");

        reject.MarkReturned(DateTime.Now);

        Assert.Equal(RejectOrderStatus.ReturnedToSupplier, reject.Status);
        Assert.True(reject.IsHandled);

        // 已退运的单再改成报废，库存会被扣第二次
        Assert.Throws<DomainException>(() => reject.MarkScrapped(DateTime.Now));
    }

    [Fact]
    public void 拒收单数量必须大于零()
    {
        Assert.Throws<DomainException>(() => RejectOrder.Create(
            "RJ202611280003", 1, 1, 1, Quantity.Zero, "PCS", "外观破损"));
    }
}
