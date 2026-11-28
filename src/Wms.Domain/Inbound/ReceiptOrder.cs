using Wms.Domain.Common;

namespace Wms.Domain.Inbound;

/// <summary>
/// 收货单（聚合根）。
///
/// 状态由行的状态推导，而不是各行自己说了算：
/// 所有行点收完 → 单变「已收货」；所有行上架或判不合格 → 单变「已完成」。
/// 这条推导必须写在聚合内部，否则"单状态"和"行状态"会各说各话，
/// 看板上显示已收货、实际还有一行没点收，就没人再相信系统了。
///
/// 它不持有库存：收货只产生"待上架任务"，真正改库存是上架时通过
/// 库存域的写入口完成（AGENTS.md §3.2，入库域不得直接改库存表）。
/// </summary>
public sealed class ReceiptOrder : AuditedEntity
{
    private readonly List<ReceiptOrderLine> _lines = [];

    /// <summary>收货单号，如 RC20261117000001。由 NumberingRule 原子取号。</summary>
    public string ReceiptNo { get; private set; } = string.Empty;

    /// <summary>供应商。生产入库时为空。</summary>
    public long? SupplierId { get; private set; }

    /// <summary>收货仓库。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>来源类型。</summary>
    public ReceiptSourceType SourceType { get; private set; }

    /// <summary>上游单号（采购订单 / 工单 / 原发货单）。</summary>
    public string? SourceNo { get; private set; }

    /// <summary>单据状态。</summary>
    public ReceiptOrderStatus Status { get; private set; } = ReceiptOrderStatus.WaitReceive;

    /// <summary>预计到货日期。</summary>
    public DateOnly? ExpectedArrivalDate { get; private set; }

    /// <summary>实际到货时间（第一次点收时写入）。</summary>
    public DateTime? ActualArrivalAt { get; private set; }

    /// <summary>应收合计，由行汇总。</summary>
    public Quantity TotalExpectedQty { get; private set; }

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>明细行（只读视图：外部不能直接增删集合）。</summary>
    public IReadOnlyCollection<ReceiptOrderLine> Lines => _lines;

    /// <summary>
    /// 建单。
    ///
    /// 采购收货必须带供应商 —— 没有供应商，短装和拒收都找不到人追责；
    /// 生产入库则相反，带供应商反而是数据错误。
    /// </summary>
    public static ReceiptOrder Create(
        string receiptNo,
        long warehouseId,
        ReceiptSourceType sourceType,
        long? supplierId = null,
        string? sourceNo = null,
        DateOnly? expectedArrivalDate = null,
        string? remark = null)
    {
        if (string.IsNullOrWhiteSpace(receiptNo))
        {
            throw new DomainException("收货单号不能为空。");
        }

        if (warehouseId <= 0)
        {
            throw new DomainException("收货单必须指定仓库。");
        }

        if (!Enum.IsDefined(sourceType))
        {
            throw new DomainException($"来源类型 {(byte)sourceType} 不合法，只允许 1~3。");
        }

        if (sourceType == ReceiptSourceType.Purchase && (supplierId is null || supplierId <= 0))
        {
            throw new DomainException("采购收货必须指定供应商：否则短装和拒收都无法追责。");
        }

        return new ReceiptOrder
        {
            ReceiptNo = receiptNo.Trim(),
            WarehouseId = warehouseId,
            SourceType = sourceType,
            SupplierId = supplierId,
            SourceNo = string.IsNullOrWhiteSpace(sourceNo) ? null : sourceNo.Trim(),
            ExpectedArrivalDate = expectedArrivalDate,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim(),
            Status = ReceiptOrderStatus.WaitReceive
        };
    }

    /// <summary>
    /// 加一行。行号自增，汇总数量同步更新 ——
    /// 这就是"行不能自己 new"的原因：汇总必须由聚合维护，否则迟早对不上。
    /// </summary>
    public ReceiptOrderLine AddLine(long materialId, string unitCode, Quantity expectedQuantity, string? remark = null)
    {
        if (Status != ReceiptOrderStatus.WaitReceive)
        {
            throw new DomainException($"单据已处于 {Status}，不能再加行。");
        }

        var line = ReceiptOrderLine.Create(Id, _lines.Count + 1, materialId, unitCode, expectedQuantity, remark);
        _lines.Add(line);
        TotalExpectedQty += expectedQuantity;

        return line;
    }

    /// <summary>按行号取行，取不到抛出业务异常（而不是返回 null 让调用方写 if）。</summary>
    public ReceiptOrderLine GetLine(int lineNumber) =>
        _lines.FirstOrDefault(line => line.LineNumber == lineNumber)
        ?? throw new DomainException($"收货单 {ReceiptNo} 没有第 {lineNumber} 行。");

    /// <summary>
    /// 点收某一行，并顺带推进单据状态。
    ///
    /// 为什么把"行点收"和"单状态推进"放在同一个方法里？
    /// 分成两步就会有人只调第一步，系统于是长期停在"有待收行、单却是已收货"的矛盾状态。
    /// 让正确的用法最短，是防止误用的最有效手段。
    /// </summary>
    public void ReceiveLine(
        int lineNumber,
        Quantity receivedQuantity,
        Quantity rejectedQuantity,
        string? batchNo = null,
        DateOnly? productionDate = null,
        DateOnly? expiryDate = null)
    {
        var line = GetLine(lineNumber);
        line.Receive(receivedQuantity, rejectedQuantity, batchNo, productionDate, expiryDate);

        ActualArrivalAt ??= DateTime.Now;

        if (_lines.All(x => x.Status != ReceiptLineStatus.WaitReceive))
        {
            Status = ReceiptOrderStatus.Received;
        }

        // 全部行都是「全拒收」时，这张单已经没有后续动作了：
        // 不在这里收口，它会永远停在「已收货」，看板上一直挂着一条"待处理"。
        TryComplete();
    }

    /// <summary>开始质检：把指定行从「已收」推进到「质检中」。</summary>
    public void StartInspection(int lineNumber)
    {
        GetLine(lineNumber).StartInspection();
        Status = ReceiptOrderStatus.Inspecting;
    }

    /// <summary>提交质检结果，并在全部行有结果后推进单据状态。</summary>
    public void SubmitInspection(int lineNumber, Quantity qualified, Quantity unqualified)
    {
        GetLine(lineNumber).CompleteInspection(qualified, unqualified);

        // 只要还有行在等结果，单据就还是「质检中」；全部出结果后视情况推进
        if (_lines.Any(x => x.Status is ReceiptLineStatus.Received or ReceiptLineStatus.Inspecting))
        {
            return;
        }

        TryComplete();
    }

    /// <summary>标记某行已上架，并在全部行终结后完成单据。</summary>
    public void MarkLinePutaway(int lineNumber, bool inspectionExempt = false)
    {
        GetLine(lineNumber).MarkPutaway(inspectionExempt);
        TryComplete();
    }

    /// <summary>
    /// 取消单据。只允许在「待收货」阶段取消：
    /// 货已经收进来了再取消，库存和单据就对不上了 —— 那种情况该走走退货流程，而不是改状态。
    /// </summary>
    public void Cancel()
    {
        if (Status != ReceiptOrderStatus.WaitReceive)
        {
            throw new DomainException(
                $"单据当前为 {Status}，只有待收货状态可以取消；已收货的请走退货流程。");
        }

        Status = ReceiptOrderStatus.Cancelled;
    }

    /// <summary>全部行都已终结（上架、判不合格或全拒收）时，单据才算完成。</summary>
    private void TryComplete()
    {
        if (_lines.Count > 0 && _lines.All(x => x.IsFinal))
        {
            Status = ReceiptOrderStatus.Completed;
        }
    }
}
