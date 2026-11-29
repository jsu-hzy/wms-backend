using Wms.Domain.Common;

namespace Wms.Domain.Stocktake;

/// <summary>
/// 盘点明细行：一条余额的"账面快照 + 实盘数"。
///
/// 为什么必须存快照 <see cref="BookQuantity"/>，而不是过账时现查余额？
/// 现在是动态盘点：盘点期间可能有人拣货。如果过账时拿"当前现存"当账面数，
/// 差异就会算错 —— 明明少了一托（被人拣走了），系统却显示"账实相符"。
/// 快照把"盘点开始那一刻的账面"固定下来，差异才是真相。
///
/// <see cref="VarianceQuantity"/> 是数据库计算列（CountedQuantity - BookQuantity），
/// 应用层只读不写 —— 差异由数据库算，不给应用层写错的机会。
/// </summary>
public sealed class StocktakeLine
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>所属盘点任务。</summary>
    public long StocktakeTaskId { get; private set; }

    /// <summary>对应余额行。余额被清理后为空，但快照仍保留。</summary>
    public long? BalanceId { get; private set; }

    /// <summary>标签。</summary>
    public long? LabelId { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>货位。</summary>
    public long LocationId { get; private set; }

    /// <summary>批次号。</summary>
    public string? BatchNo { get; private set; }

    /// <summary>单位。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>账面数量（快照，不可改）。</summary>
    public Quantity BookQuantity { get; private set; }

    /// <summary>实盘数量。未盘时为 null。</summary>
    public Quantity? CountedQuantity { get; private set; }

    /// <summary>差异（数据库计算列，只读）。</summary>
    public decimal? VarianceQuantity { get; private set; }

    /// <summary>快照时间。</summary>
    public DateTime SnapshotAt { get; private set; }

    /// <summary>盘点时间。</summary>
    public DateTime? CountedAt { get; private set; }

    /// <summary>盘点人。</summary>
    public long? CountedBy { get; private set; }

    /// <summary>复盘数量。</summary>
    public Quantity? RecheckQuantity { get; private set; }

    /// <summary>复核人。</summary>
    public long? RecheckedBy { get; private set; }

    /// <summary>复核时间。</summary>
    public DateTime? RecheckedAt { get; private set; }

    /// <summary>行状态。</summary>
    public StocktakeLineStatus Status { get; private set; } = StocktakeLineStatus.WaitCount;

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    internal static StocktakeLine Create(
        long stocktakeTaskId,
        long? balanceId,
        long? labelId,
        long materialId,
        long locationId,
        string unitCode,
        string? batchNo,
        Quantity bookQuantity,
        DateTime snapshotAt)
    {
        if (materialId <= 0 || locationId <= 0)
        {
            throw new DomainException("盘点行必须指定物料与货位。");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException("盘点行必须指定单位。");
        }

        // 数据库有 CK_StocktakeLine_Book CHECK (BookQuantity >= 0)
        if (bookQuantity.IsNegative)
        {
            throw new DomainException("账面数量不能为负。");
        }

        return new StocktakeLine
        {
            StocktakeTaskId = stocktakeTaskId,
            BalanceId = balanceId,
            LabelId = labelId,
            MaterialId = materialId,
            LocationId = locationId,
            UnitCode = unitCode.Trim(),
            BatchNo = string.IsNullOrWhiteSpace(batchNo) ? null : batchNo.Trim(),
            BookQuantity = bookQuantity,
            SnapshotAt = snapshotAt,
            Status = StocktakeLineStatus.WaitCount
        };
    }

    /// <summary>录入实盘数量。</summary>
    public void RecordCount(Quantity counted, long? countedBy, DateTime countedAt)
    {
        if (Status is StocktakeLineStatus.Confirmed or StocktakeLineStatus.Posted)
        {
            throw new DomainException($"第 {LocationId} 货位的盘点行已确认/已过账，不能再改实盘数。");
        }

        if (counted.IsNegative)
        {
            throw new DomainException("实盘数量不能为负。");
        }

        CountedQuantity = counted;
        CountedBy = countedBy;
        CountedAt = countedAt;
        Status = StocktakeLineStatus.Counted;
    }

    /// <summary>复盘：第二人复核实盘数，差异行过账前留痕。</summary>
    public void Recheck(Quantity rechecked, long? recheckedBy, DateTime recheckedAt)
    {
        if (CountedQuantity is null)
        {
            throw new DomainException("还没有实盘数的行不能复盘。");
        }

        if (rechecked.IsNegative)
        {
            throw new DomainException("复盘数量不能为负。");
        }

        RecheckQuantity = rechecked;
        RecheckedBy = recheckedBy;
        RecheckedAt = recheckedAt;
    }

    /// <summary>标记已过账（库存已按实盘数调整）。</summary>
    public void MarkPosted()
    {
        if (CountedQuantity is null)
        {
            throw new DomainException("未录入实盘数量的行不能过账。");
        }

        Status = StocktakeLineStatus.Posted;
    }

    /// <summary>是否需要调整：已盘且有差异。</summary>
    public bool HasVariance =>
        CountedQuantity is not null && CountedQuantity.Value.Value != BookQuantity.Value;
}
