using Wms.Domain.Common;

namespace Wms.Domain.Inventory;

/// <summary>占用来源类型。1 = 拣货任务单。</summary>
public enum AllocationSourceType : byte
{
    /// <summary>拣货任务单占用。</summary>
    PickTask = 1
}

/// <summary>占用状态。</summary>
public enum AllocationStatus : byte
{
    /// <summary>占用中。</summary>
    Active = 1,

    /// <summary>已释放（任务取消）。</summary>
    Released = 2,

    /// <summary>已全部消耗（出货完成）。</summary>
    Consumed = 3
}

/// <summary>
/// 库存占用记录：谁占用了哪个余额的多少数量。
///
/// 为什么余额上的 <c>Allocated</c> 不够，还要单独一张表？
/// 因为 Allocated 只是一个汇总数字。任务取消时要精确释放"这张单占的那部分"，
/// 排查"这批货为什么分配不出去"时要回答"被哪张单占着" ——
/// 这些都只有逐条记录才能做到。
/// </summary>
public sealed class InventoryAllocation
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>被占用的余额行。</summary>
    public long BalanceId { get; private set; }

    /// <summary>标签（冗余：便于按托盘追溯）。</summary>
    public long LabelId { get; private set; }

    /// <summary>占用数量。</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>已消耗数量。</summary>
    public Quantity ConsumedQuantity { get; private set; }

    /// <summary>占用来源类型。</summary>
    public AllocationSourceType SourceType { get; private set; }

    /// <summary>占用来源单号。</summary>
    public string SourceNo { get; private set; } = string.Empty;

    /// <summary>来源行号。</summary>
    public int? SourceLineNo { get; private set; }

    /// <summary>状态。</summary>
    public AllocationStatus Status { get; private set; } = AllocationStatus.Active;

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>创建人（登录名）。</summary>
    public string CreatedBy { get; private set; } = "system";

    /// <summary>释放时间。</summary>
    public DateTime? ReleasedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>建立一条占用记录。</summary>
    public static InventoryAllocation Create(
        long balanceId,
        long labelId,
        Quantity quantity,
        AllocationSourceType sourceType,
        string sourceNo,
        int? sourceLineNo = null)
    {
        if (balanceId <= 0 || labelId <= 0)
        {
            throw new DomainException("占用记录必须指定余额与标签。");
        }

        if (quantity.IsZero || quantity.IsNegative)
        {
            throw new DomainException("占用数量必须大于 0。");
        }

        if (string.IsNullOrWhiteSpace(sourceNo))
        {
            throw new DomainException("占用记录必须注明来源单号：否则无法回答是谁占的。");
        }

        return new InventoryAllocation
        {
            BalanceId = balanceId,
            LabelId = labelId,
            Quantity = quantity,
            ConsumedQuantity = Quantity.Zero,
            SourceType = sourceType,
            SourceNo = sourceNo.Trim(),
            SourceLineNo = sourceLineNo,
            Status = AllocationStatus.Active
        };
    }

    /// <summary>释放占用（任务取消）。</summary>
    public void Release(DateTime releasedAt)
    {
        if (Status != AllocationStatus.Active)
        {
            throw new DomainException($"占用记录当前为 {Status}，不能重复释放。");
        }

        Status = AllocationStatus.Released;
        ReleasedAt = releasedAt;
    }

    /// <summary>登记消耗（出货）。全部消耗完时状态转 Consumed。</summary>
    public void Consume(Quantity quantity)
    {
        if (Status != AllocationStatus.Active)
        {
            throw new DomainException($"占用记录当前为 {Status}，不能继续消耗。");
        }

        if (ConsumedQuantity + quantity > Quantity)
        {
            throw new DomainException(
                $"消耗数量超过占用量。占用 {Quantity}，已消耗 {ConsumedQuantity}，本次 {quantity}。");
        }

        ConsumedQuantity += quantity;

        if (ConsumedQuantity >= Quantity)
        {
            Status = AllocationStatus.Consumed;
        }
    }
}
