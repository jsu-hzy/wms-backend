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

    /// <summary>
    /// 质检合格数量。质检前为 0。
    ///
    /// 为什么要单独落两个数量，而不是只留一个状态？
    /// 上架数量、拒收单数量、单据完成判断都要读具体数量，
    /// 只凭状态（合格/不合格）推不出"上架多少、退多少"。
    /// </summary>
    public Quantity QualifiedQuantity { get; private set; }

    /// <summary>质检不合格数量。质检前为 0。</summary>
    public Quantity UnqualifiedQuantity { get; private set; }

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

        // 拒收不能大于实收：只到了 5 件却说拒收 6 件，说明点数录错了。
        // 更重要的是，放过去会让「待检量 = 实收 − 拒收」变成负数，
        // 之后质检的"合格 + 不合格 = 待检量"永远凑不平，整行卡死到不了终态。
        if (rejectedQuantity > receivedQuantity)
        {
            throw new DomainException(
                $"拒收数量（{rejectedQuantity.Value}）不能超过实收数量（{receivedQuantity.Value}）。");
        }

        // 超收上限 1.5 倍只比「实收」。
        // 实收是到货清点总数，拒收是其中的一部分 —— 旧规则把两者相加再比，
        // 等于把拒收算了两次，导致「应收 10、到货 10、全部拒收」这种正常场景被判成超收，
        // 单据从此卡在无法质检也无法完成的状态。
        // 与数据库 CK_ReceiptOrderLine_NotExceed 保持同一条口径。
        var upperBound = Quantity.Of(ExpectedQuantity.Value * 1.5m);
        if (receivedQuantity > upperBound)
        {
            throw new DomainException(
                $"实收（{receivedQuantity.Value}）超过应收（{ExpectedQuantity.Value}）的 1.5 倍，疑似录错数量。");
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

        // 实收全被拒收（或实收就是 0）时，这一行没有任何可检、可上架的货。
        // 必须直接进「全拒收」终态：否则它会停在「已收」，既进不了质检也上不了架，
        // 单据就永远等不到一个已经不可能再变的行。
        Status = PendingInspectionQuantity.IsZero
            ? ReceiptLineStatus.Rejected
            : ReceiptLineStatus.Received;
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

        var inspected = PendingInspectionQuantity;

        // 全拒收的行没有可检的货，走到这里说明调用顺序错了，直接拒绝
        if (inspected.IsZero)
        {
            throw new DomainException(
                $"第 {LineNumber} 行实收已全部拒收，没有可检验的数量。");
        }

        if (qualifiedQuantity + unqualifiedQuantity != inspected)
        {
            throw new DomainException(
                $"合格({qualifiedQuantity.Value}) + 不合格({unqualifiedQuantity.Value}) 必须等于待检数量({inspected.Value})，差额无法追溯。");
        }

        QualifiedQuantity = qualifiedQuantity;
        UnqualifiedQuantity = unqualifiedQuantity;

        // 状态由数量推导，三种情况必须分开：
        // 全合格 → 可整行上架；全不合格 → 只能退运；部分合格 → 上架合格的那部分，剩余走拒收。
        // 写成一个三元表达式会丢掉「部分合格」，而那正是最常见的现场情况。
        Status = unqualifiedQuantity.IsZero
            ? ReceiptLineStatus.Qualified
            : qualifiedQuantity.IsZero
                ? ReceiptLineStatus.Unqualified
                : ReceiptLineStatus.PartiallyQualified;
    }

    /// <summary>
    /// 标记已上架。
    ///
    /// 允许「合格」与「部分合格」两种状态进入：
    /// 部分合格的行只上架合格的那部分（数量由 <see cref="PutawayQuantity"/> 给出），
    /// 不合格部分必须已经在质检环节转成拒收单 —— 所以到这里仍可视为"该上架的已经上架"。
    /// 全不合格与全拒收不允许上架：那等于把不良品混进可用库存。
    /// </summary>
    /// <param name="inspectionExempt">
    /// 物料是否免检。免检物料没有质检环节（质检会因「没有待检库存」被拒），
    /// 所以「已收」就是它的可上架起点；需检物料仍必须质检出结果。
    /// </param>
    public void MarkPutaway(bool inspectionExempt = false)
    {
        if (inspectionExempt && Status == ReceiptLineStatus.Received)
        {
            Status = ReceiptLineStatus.Putaway;
            return;
        }

        if (Status is not (ReceiptLineStatus.Qualified or ReceiptLineStatus.PartiallyQualified))
        {
            throw new DomainException(
                $"第 {LineNumber} 行当前状态为 {Status}，只有合格或部分合格才能上架；" +
                "不合格与全拒收请走拒收流程。");
        }

        Status = ReceiptLineStatus.Putaway;
    }

    /// <summary>待检数量 = 实收 − 拒收。点收后即为该行真正能进质检的货量。</summary>
    public Quantity PendingInspectionQuantity => ReceivedQuantity - RejectedQuantity;

    /// <summary>
    /// 可上架数量 = 合格数量。
    ///
    /// 上架动作必须读这个值，而不是「实收 − 拒收」——
    /// 后者会把不合格的货一起算进可用库存，正是"账上有、货不能用"的根源。
    /// </summary>
    public Quantity PutawayQuantity => QualifiedQuantity;

    /// <summary>
    /// 该行是否已经走完流程（不会再变）。
    /// 全拒收也算终态：它没有可检的货，不该拖住单据完成。
    /// </summary>
    public bool IsFinal =>
        Status is ReceiptLineStatus.Putaway
            or ReceiptLineStatus.Unqualified
            or ReceiptLineStatus.Rejected;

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
