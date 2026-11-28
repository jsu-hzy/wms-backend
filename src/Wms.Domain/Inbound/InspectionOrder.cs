using Wms.Domain.Common;

namespace Wms.Domain.Inbound;

/// <summary>
/// 质检结论。与数据库 <c>CK_InspectionOrder_Result</c>（1..4）一一对应。
///
/// 注意：这个枚举描述的是「这一批货的判定」，不是「每一个的数量」。
/// 部分合格时结果是 <see cref="Unqualified"/>（因为确实有不合格品），
/// 具体拆成多少合格、多少不合格，看 <see cref="InspectionOrder.QualifiedQuantity"/>。
/// 把两件事塞进一个枚举，就会退化成"整行二选一"，那正是要修掉的旧模型。
/// </summary>
public enum InspectionResult : byte
{
    /// <summary>待检：单已建，结果未出。</summary>
    Pending = 1,

    /// <summary>合格：全部可放行。</summary>
    Qualified = 2,

    /// <summary>不合格：存在不合格品，需走拒收流程。</summary>
    Unqualified = 3,

    /// <summary>让步接收：不合格但生产急需，经审批特批放行。</summary>
    Concession = 4
}

/// <summary>
/// 质检单（IQC）：一次检验的完整记录。
///
/// 为什么必须单独建单，而不是把结果写在收货行上？
/// 1. 一行可能抽检多次（首批检、复检、加严检），写在行上会把历史覆盖掉；
/// 2. 让步接收要记审批人，行上没有这个字段，硬塞进去就是"审计信息记在业务表"；
/// 3. 拒收单要引用"是哪次检验判不合格的"，没有检验单就只能靠时间猜。
///
/// 它不继承 <see cref="AuditedEntity"/>：表里只有 CreatedAt 与 RowVersion，
/// 没有 CreatedBy/UpdatedAt，继承会让 EF 去映射不存在的列。
/// </summary>
public sealed class InspectionOrder
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>质检单号，如 QC20261128000001。由 NumberingRule(IQC) 生成。</summary>
    public string InspectionNo { get; private set; } = string.Empty;

    /// <summary>被检验的收货行。</summary>
    public long ReceiptOrderLineId { get; private set; }

    /// <summary>按标签检验时填；按批次抽检时为空。</summary>
    public long? LabelId { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>检验数量（= 该行的待检量）。</summary>
    public Quantity InspectedQuantity { get; private set; }

    /// <summary>合格数量。</summary>
    public Quantity QualifiedQuantity { get; private set; }

    /// <summary>不合格数量。</summary>
    public Quantity UnqualifiedQuantity { get; private set; }

    /// <summary>判定结果。</summary>
    public InspectionResult Result { get; private set; } = InspectionResult.Pending;

    /// <summary>检验员（员工 Id）。</summary>
    public long? InspectorId { get; private set; }

    /// <summary>出结果时间。</summary>
    public DateTime? InspectedAt { get; private set; }

    /// <summary>让步接收审批人（登录名）。有值即代表这次不合格被特批放行。</summary>
    public string? ConcessionApprovedBy { get; private set; }

    /// <summary>备注（不合格描述、让步理由）。</summary>
    public string? Remark { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    private InspectionOrder()
    {
    }

    /// <summary>
    /// 建检验单。数量取该行的待检量（实收 − 拒收），不接受调用方另说一个数 ——
    /// 允许另说，就会出现"检验数量和收货数量对不上"的账。
    /// </summary>
    public static InspectionOrder Create(
        string inspectionNo,
        long receiptOrderLineId,
        long materialId,
        Quantity inspectedQuantity,
        long? labelId = null,
        string? remark = null)
    {
        if (string.IsNullOrWhiteSpace(inspectionNo))
        {
            throw new DomainException("质检单号不能为空。");
        }

        if (receiptOrderLineId <= 0)
        {
            throw new DomainException("质检单必须挂在收货行上。");
        }

        if (materialId <= 0)
        {
            throw new DomainException("质检单必须指定物料。");
        }

        if (inspectedQuantity.IsZero || inspectedQuantity.IsNegative)
        {
            throw new DomainException("检验数量必须大于 0：全拒收的行没有可检的货。");
        }

        return new InspectionOrder
        {
            InspectionNo = inspectionNo.Trim(),
            ReceiptOrderLineId = receiptOrderLineId,
            LabelId = labelId,
            MaterialId = materialId,
            InspectedQuantity = inspectedQuantity,
            QualifiedQuantity = Quantity.Zero,
            UnqualifiedQuantity = Quantity.Zero,
            Result = InspectionResult.Pending,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim()
        };
    }

    /// <summary>
    /// 出检验结果。
    ///
    /// 合格 + 不合格必须等于检验数量：差额在库存里极难事后追查，
    /// 所以宁可当场拒绝，也不允许"先存着以后再说"。
    /// </summary>
    public void Complete(
        Quantity qualifiedQuantity,
        Quantity unqualifiedQuantity,
        long? inspectorId,
        DateTime inspectedAt,
        string? remark = null)
    {
        if (Result != InspectionResult.Pending)
        {
            throw new DomainException($"质检单 {InspectionNo} 已出结果（{Result}），不能重复提交。");
        }

        if (qualifiedQuantity.IsNegative || unqualifiedQuantity.IsNegative)
        {
            throw new DomainException("合格与不合格数量不能为负数。");
        }

        if (qualifiedQuantity + unqualifiedQuantity != InspectedQuantity)
        {
            throw new DomainException(
                $"合格({qualifiedQuantity.Value}) + 不合格({unqualifiedQuantity.Value}) " +
                $"必须等于检验数量({InspectedQuantity.Value})，差额无法追溯。");
        }

        QualifiedQuantity = qualifiedQuantity;
        UnqualifiedQuantity = unqualifiedQuantity;
        InspectorId = inspectorId;
        InspectedAt = inspectedAt;

        if (!string.IsNullOrWhiteSpace(remark))
        {
            Remark = remark.Trim();
        }

        // 只要存在不合格品，判定就是「不合格」——哪怕大部分是好的。
        // 是否放行由让步接收单独审批，不在这里替质量部门做决定。
        Result = unqualifiedQuantity.IsZero
            ? InspectionResult.Qualified
            : InspectionResult.Unqualified;
    }

    /// <summary>
    /// 让步接收：不合格但经审批放行。
    ///
    /// 为什么必须留审批人？因为这是"明知不合格还放行"，
    /// 出了质量问题要能追到是谁签的字。没有审批人的让步接收等于没有控制。
    /// </summary>
    public void ApproveConcession(string approvedBy, DateTime approvedAt, string? remark = null)
    {
        if (Result != InspectionResult.Unqualified)
        {
            throw new DomainException(
                $"质检单 {InspectionNo} 当前结果 {Result}，只有「不合格」才能走让步接收。");
        }

        if (string.IsNullOrWhiteSpace(approvedBy))
        {
            throw new DomainException("让步接收必须记录审批人。");
        }

        Result = InspectionResult.Concession;
        ConcessionApprovedBy = approvedBy.Trim();
        InspectedAt ??= approvedAt;

        if (!string.IsNullOrWhiteSpace(remark))
        {
            Remark = remark.Trim();
        }
    }

    /// <summary>该次检验是否已有结论（待检状态不算）。</summary>
    public bool HasResult => Result != InspectionResult.Pending;

    /// <summary>
    /// 可放行数量：判定合格，或虽不合格但已批准让步接收时，全部检验数量都可放行。
    /// 其余情况只放行合格的那部分。
    /// </summary>
    public Quantity ReleasableQuantity => Result switch
    {
        InspectionResult.Qualified => QualifiedQuantity,
        InspectionResult.Concession => QualifiedQuantity + UnqualifiedQuantity,
        _ => QualifiedQuantity
    };
}
