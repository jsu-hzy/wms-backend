using Wms.Domain.Common;

namespace Wms.Domain.Inbound;

/// <summary>
/// 拒收单状态。与数据库 <c>CK_RejectOrder_Status</c>（1..3）一致，语义取自建表注释：
/// 1 新建、2 已退回供应商、3 已报废。
///
/// 为什么只有两个终态，没有「已处理」这种模糊状态？
/// 因为拒收的货只有两条真实去向：还给供应商，或者就地报废。
/// 一个笼统的「已处理」等于没记，月底对账时没人说得清这批货到底去哪了。
/// </summary>
public enum RejectOrderStatus : byte
{
    /// <summary>新建：判定不合格，货还在库里（暂存位），等处置。</summary>
    Created = 1,

    /// <summary>已退回供应商：实物已退运，库存已扣回。</summary>
    ReturnedToSupplier = 2,

    /// <summary>已报废：实物已报废，库存已扣回。</summary>
    Scrapped = 3,

    /// <summary>让步接收：经审批特批放行，库存已回补到可用。</summary>
    Concession = 4,

    /// <summary>冻结待退：货仍在库但被锁住，等采购退回。</summary>
    Frozen = 5
}

/// <summary>
/// 拒收单：质检不合格（或现场全拒收）的货的处置凭证。
///
/// 为什么不合格必须开单，不能只在收货行上记一个数字？
/// 1. 货还在库里，账面必须能回答"这 2 件现在是什么状态、什么时候处理掉"；
/// 2. 退运要给采购/供应商一个单据号，否则对账时对方不认；
/// 3. 「不合格」是判定，「退运/报废」是处置，两件事必须分开留痕。
///
/// 不继承 <see cref="AuditedEntity"/>：表里只有 CreatedAt/CreatedBy/RowVersion，
/// 没有 UpdatedAt/UpdatedBy。
/// </summary>
public sealed class RejectOrder
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>拒收单号，如 RJ202611280001（4 位流水，来自真实需求）。</summary>
    public string RejectNo { get; private set; } = string.Empty;

    /// <summary>来源收货单。</summary>
    public long ReceiptOrderId { get; private set; }

    /// <summary>来源收货行。</summary>
    public long ReceiptOrderLineId { get; private set; }

    /// <summary>关联标签；按批次拒收时可能为空。</summary>
    public long? LabelId { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>拒收数量。</summary>
    public Quantity RejectQuantity { get; private set; }

    /// <summary>单位。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>拒收原因（必填）。</summary>
    public string RejectReason { get; private set; } = string.Empty;

    /// <summary>状态。</summary>
    public RejectOrderStatus Status { get; private set; } = RejectOrderStatus.Created;

    /// <summary>处置完成时间。</summary>
    public DateTime? HandledAt { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>创建人（登录名）。</summary>
    public string CreatedBy { get; private set; } = "system";

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    private RejectOrder()
    {
    }

    /// <summary>
    /// 开拒收单。
    ///
    /// 原因必填不是形式主义：没有原因，三个月后就没人知道
    /// 这批货是"来料破损"还是"规格不符"，供应商考核和索赔都无从谈起。
    /// </summary>
    public static RejectOrder Create(
        string rejectNo,
        long receiptOrderId,
        long receiptOrderLineId,
        long materialId,
        Quantity rejectQuantity,
        string unitCode,
        string rejectReason,
        long? labelId = null,
        string? createdBy = null)
    {
        if (string.IsNullOrWhiteSpace(rejectNo))
        {
            throw new DomainException("拒收单号不能为空。");
        }

        if (receiptOrderLineId <= 0 || receiptOrderId <= 0)
        {
            throw new DomainException("拒收单必须挂在收货单与收货行上。");
        }

        if (materialId <= 0)
        {
            throw new DomainException("拒收单必须指定物料。");
        }

        if (rejectQuantity.IsZero || rejectQuantity.IsNegative)
        {
            throw new DomainException("拒收数量必须大于 0。");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException("拒收单必须指定单位。");
        }

        if (string.IsNullOrWhiteSpace(rejectReason))
        {
            throw new DomainException("拒收必须填写原因：没有原因，事后无法追责。");
        }

        return new RejectOrder
        {
            RejectNo = rejectNo.Trim(),
            ReceiptOrderId = receiptOrderId,
            ReceiptOrderLineId = receiptOrderLineId,
            LabelId = labelId,
            MaterialId = materialId,
            RejectQuantity = rejectQuantity,
            UnitCode = unitCode.Trim(),
            RejectReason = rejectReason.Trim(),
            Status = RejectOrderStatus.Created,
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim()
        };
    }

    /// <summary>退回供应商。</summary>
    public void MarkReturned(DateTime handledAt) => Finish(RejectOrderStatus.ReturnedToSupplier, handledAt);

    /// <summary>就地报废。</summary>
    public void MarkScrapped(DateTime handledAt) => Finish(RejectOrderStatus.Scrapped, handledAt);

    /// <summary>让步接收：特批放行，货重新计入可用库存。</summary>
    public void MarkConcession(DateTime handledAt) => Finish(RejectOrderStatus.Concession, handledAt);

    /// <summary>冻结待退：货不退回也不报废，先锁在库里等采购处理。</summary>
    public void MarkFrozen(DateTime handledAt) => Finish(RejectOrderStatus.Frozen, handledAt);

    /// <summary>
    /// 收口到终态。只允许从「新建」出发 ——
    /// 已退运的单再改成报废，库存会被扣第二次。
    /// </summary>
    private void Finish(RejectOrderStatus target, DateTime handledAt)
    {
        if (Status != RejectOrderStatus.Created)
        {
            throw new DomainException(
                $"拒收单 {RejectNo} 当前为 {Status}，已经处置过，不能重复处理。");
        }

        Status = target;
        HandledAt = handledAt;
    }

    /// <summary>是否已处置完成。</summary>
    public bool IsHandled => Status is RejectOrderStatus.ReturnedToSupplier
        or RejectOrderStatus.Scrapped
        or RejectOrderStatus.Concession
        or RejectOrderStatus.Frozen;
}
