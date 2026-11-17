using Wms.Domain.Common;

namespace Wms.Domain.Inventory;

/// <summary>
/// 标签（LPN / 托盘码）。库存的唯一身份证。
///
/// 为什么库存必须挂标签，不能只按"物料 + 批次"？
/// 因为物理上每托货都是一张标签：同物料同批次可能分成三托、
/// 放两个货位、一托待检一托可用。按"物料+批次"记账，
/// 这三种情况会被压成一条，部分出库和移库就再也说不清。
///
/// 为什么 <see cref="InitialQuantity"/> 写入后永不修改？
/// 它是"收货时到底收到多少"的原始凭证，用于追溯；
/// 当前数量看 InventoryBalance.OnHand。两者语义不同，不能共用一个字段，
/// 否则一旦发现盘亏，你连"当初收了多少"都查不到。
/// </summary>
public sealed class Label : AuditedEntity
{
    /// <summary>标签码（条码内容），全局唯一。</summary>
    public string LabelCode { get; private set; } = string.Empty;

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>批次号。不管批次的物料为 null。</summary>
    public string? BatchNo { get; private set; }

    /// <summary>收货时的原始数量。不可变。</summary>
    public Quantity InitialQuantity { get; private set; }

    /// <summary>单位。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>生产日期。</summary>
    public DateOnly? ProductionDate { get; private set; }

    /// <summary>有效期。FEFO 策略依赖它。</summary>
    public DateOnly? ExpiryDate { get; private set; }

    /// <summary>供应商（生产入库为空）。</summary>
    public long? SupplierId { get; private set; }

    /// <summary>来源类型。</summary>
    public LabelSourceType SourceType { get; private set; }

    /// <summary>来源单号。弱引用：不建外键，避免库存域被入库域的单据结构绑架。</summary>
    public string? SourceNo { get; private set; }

    /// <summary>标签状态。</summary>
    public LabelStatus LabelStatus { get; private set; } = LabelStatus.Normal;

    /// <summary>
    /// 生成标签。
    /// 效期必须晚于生产日期：这类脏数据一旦进库，FEFO 排序会全乱，
    /// 结果就是"先拣了快过期的货"变成"先拣了已经过期的货"。
    /// </summary>
    public static Label Create(
        string labelCode,
        long materialId,
        string unitCode,
        Quantity initialQuantity,
        LabelSourceType sourceType,
        string? batchNo = null,
        DateOnly? productionDate = null,
        DateOnly? expiryDate = null,
        long? supplierId = null,
        string? sourceNo = null)
    {
        if (string.IsNullOrWhiteSpace(labelCode))
        {
            throw new DomainException("标签码不能为空。");
        }

        if (materialId <= 0)
        {
            throw new DomainException("标签必须指定物料。");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException("标签必须指定单位。");
        }

        if (initialQuantity.IsZero || initialQuantity.IsNegative)
        {
            throw new DomainException("标签初始数量必须大于 0。");
        }

        if (!Enum.IsDefined(sourceType))
        {
            throw new DomainException($"标签来源类型 {(byte)sourceType} 不合法。");
        }

        if (productionDate.HasValue && expiryDate.HasValue && expiryDate.Value <= productionDate.Value)
        {
            throw new DomainException(
                $"有效期（{expiryDate:yyyy-MM-dd}）必须晚于生产日期（{productionDate:yyyy-MM-dd}）。");
        }

        return new Label
        {
            LabelCode = labelCode.Trim(),
            MaterialId = materialId,
            UnitCode = unitCode.Trim(),
            InitialQuantity = initialQuantity,
            SourceType = sourceType,
            BatchNo = string.IsNullOrWhiteSpace(batchNo) ? null : batchNo.Trim(),
            ProductionDate = productionDate,
            ExpiryDate = expiryDate,
            SupplierId = supplierId,
            SourceNo = string.IsNullOrWhiteSpace(sourceNo) ? null : sourceNo.Trim(),
            LabelStatus = LabelStatus.Normal
        };
    }

    /// <summary>货已用完（数量归零）。用完的标签不能再次上架。</summary>
    public void MarkConsumed() => LabelStatus = LabelStatus.Normal;

    /// <summary>作废标签（录错、破损重打）。作废后不能再产生库存。</summary>
    public void Void()
    {
        if (LabelStatus == LabelStatus.Consumed)
        {
            throw new DomainException($"标签 {LabelCode} 已用尽，不能作废。");
        }

        LabelStatus = LabelStatus.Voided;
    }
}
