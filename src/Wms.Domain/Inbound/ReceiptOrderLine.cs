using Wms.Domain.Common;

namespace Wms.Domain.Inbound;

/// <summary>
/// 收货单行：一个物料 + 一个批次。
///
/// 为什么行不是聚合根？
/// 行的数量、状态必须和单据头一起成立（"所有行都收完了这张单才算已收货"）。
/// 允许外部直接拿一行去改数量，单据头就永远不知道整体到哪一步了，
/// 于是会出现"单还没收货、行已经上架"这种自相矛盾的状态。
///
/// 它不继承 <see cref="AuditedEntity"/>：数据库里这张表只有 CreatedAt 与 RowVersion，
/// 没有 CreatedBy/UpdatedAt。行的"谁改的"由单据头的审计字段代表。
/// </summary>
public sealed class ReceiptOrderLine
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>所属收货单。</summary>
    public long ReceiptOrderId { get; private set; }

    /// <summary>行号，从 1 开始。与单号一起唯一。</summary>
    public int LineNumber { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>单位。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>应收数量。</summary>
    public Quantity ExpectedQuantity { get; private set; }

    /// <summary>实收数量（合格待检的部分）。</summary>
    public Quantity ReceivedQuantity { get; private set; }

    /// <summary>拒收数量（现场就看出破损/短装，不进质检）。</summary>
    public Quantity RejectedQuantity { get; private set; }

    /// <summary>批次号。管批次的物料收货时必须给。</summary>
    public string? BatchNo { get; private set; }

    /// <summary>生产日期。</summary>
    public DateOnly? ProductionDate { get; private set; }

    /// <summary>有效期。效期物料必须有。</summary>
    public DateOnly? ExpiryDate { get; private set; }

    /// <summary>行状态。</summary>
    public ReceiptLineStatus Status { get; private set; } = ReceiptLineStatus.WaitReceive;

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>
    /// 建行。只允许单据内部调用（internal），
    /// 外部要加行必须走 <see cref="ReceiptOrder.AddLine"/>，这样单据头才能维护汇总数量。
    /// </summary>
    internal static ReceiptOrderLine Create(
        long receiptOrderId,
        int lineNumber,
        long materialId,
        string unitCode,
        Quantity expectedQuantity,
        string? remark = null)
    {
        if (materialId <= 0)
        {
            throw new DomainException("收货行必须指定物料。");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException("收货行必须指定单位。");
        }

        if (expectedQuantity.IsZero || expectedQuantity.IsNegative)
        {
            throw new DomainException("应收数量必须大于 0。");
        }

        return new ReceiptOrderLine
        {
            ReceiptOrderId = receiptOrderId,
            LineNumber = lineNumber,
            MaterialId = materialId,
            UnitCode = unitCode.Trim(),
            ExpectedQuantity = expectedQuantity,
            Status = ReceiptLineStatus.WaitReceive,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim()
        };
    }

    /// <summary>
    /// 点收。
    ///
    /// 为什么允许"实收 &lt; 应收"？因为短装是常态，单据上必须如实记录，
    /// 而不是逼着现场凑数。差额会留在应收/实收的差值里，用于供应商考核。
    ///
    /// 为什么拒收数量要单独记？因为它不进入质检，也不进库存；
    /// 如果混进实收里再靠质检扣掉，"收到过多少货"就永远算不清了。
    /// </summary>
    public void Receive(
        Quantity receivedQuantity,
        Quantity rejectedQuantity,
        string? batchNo = null,
        DateOnly? productionDate = null,
        DateOnly? expiryDate = null)
    {
        EnsureStatus(ReceiptLineStatus.WaitReceive, "点收");

        if (receivedQuantity.IsNegative || rejectedQuantity.IsNegative)
        {
            throw new DomainException("实收与拒收数量不能为负数。");
        }

        if (receivedQuantity.IsZero && rejectedQuantity.IsZero)
        {
            throw new DomainException("实收与拒收数量不能同时为 0，至少要记录收到了多少。");
        }

        // 与数据库 CK_ReceiptOrderLine_NotExceed 同一条红线（1.5 倍），但在领域层先拦：
        // 数据库报的错是一串约束名，现场看不懂；这里的提示能直接告诉点数的人哪一步错了
        var upperBound = Quantity.Of(ExpectedQuantity.Value * 1.5m);
        if (receivedQuantity + rejectedQuantity > upperBound)
        {
            throw new DomainException(
                $"实收 + 拒收（{(receivedQuantity + rejectedQuantity).Value}）超过应收（{ExpectedQuantity.Value}）的 1.5 倍，疑似录错数量。");
        }

        if (productionDate.HasValue && expiryDate.HasValue && expiryDate.Value <= productionDate.Value)
        {
            throw new DomainException(
                $"有效期（{expiryDate:yyyy-MM-dd}）必须晚于生产日期（{productionDate:yyyy-MM-dd}）。");
        }

        ReceivedQuantity = receivedQuantity;
        RejectedQuantity = rejectedQuantity;
        BatchNo = string.IsNullOrWhiteSpace(batchNo) ? null : batchNo.Trim();
        ProductionDate = productionDate;
        ExpiryDate = expiryDate;
        Status = ReceiptLineStatus.Received;
    }

    /// <summary>开始质检。</summary>
    public void StartInspection()
    {
        EnsureStatus(ReceiptLineStatus.Received, "开始质检");
        Status = ReceiptLineStatus.Inspecting;
    }

    /// <summary>
    /// 质检出结果。
    ///
    /// 关键规则：合格 + 不合格 必须等于"实收 - 拒收"。
    /// 不等就说明有货凭空消失或凭空出现 —— 这类差额在库存系统里极难事后追查，
    /// 所以宁可当场拒绝，也不允许"先存着以后再说"。
    /// </summary>
    public void CompleteInspection(Quantity qualifiedQuantity, Quantity unqualifiedQuantity)
    {
        EnsureStatus(ReceiptLineStatus.Inspecting, "提交质检结果");

        if (qualifiedQuantity.IsNegative || unqualifiedQuantity.IsNegative)
        {
            throw new DomainException("合格与不合格数量不能为负数。");
        }

        var inspected = ReceivedQuantity - RejectedQuantity;
        if (qualifiedQuantity + unqualifiedQuantity != inspected)
        {
            throw new DomainException(
                $"合格({qualifiedQuantity.Value}) + 不合格({unqualifiedQuantity.Value}) 必须等于待检数量({inspected.Value})，差额无法追溯。");
        }

        Status = unqualifiedQuantity.IsZero
            ? ReceiptLineStatus.Qualified
            : ReceiptLineStatus.Unqualified;
    }

    /// <summary>
    /// 标记已上架。只允许合格行上架 —— 不合格的货上架等于把不良品混进可用库存。
    /// </summary>
    public void MarkPutaway()
    {
        EnsureStatus(ReceiptLineStatus.Qualified, "上架");
        Status = ReceiptLineStatus.Putaway;
    }

    /// <summary>该行是否已经走完流程（不会再变）。</summary>
    public bool IsFinal => Status is ReceiptLineStatus.Putaway or ReceiptLineStatus.Unqualified;

    /// <summary>
    /// 状态白名单校验集中在一处：提示语格式统一，改一处全生效。
    /// 如果每个方法各写一遍 if，早晚出现某个方法漏判。
    /// </summary>
    private void EnsureStatus(ReceiptLineStatus expected, string action)
    {
        if (Status != expected)
        {
            throw new DomainException(
                $"第 {LineNumber} 行当前状态为 {Status}，只有 {expected} 状态才能{action}。");
        }
    }
}
