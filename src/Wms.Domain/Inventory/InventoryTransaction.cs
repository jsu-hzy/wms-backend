using Wms.Domain.Common;

namespace Wms.Domain.Inventory;

/// <summary>
/// 库存流水。**只增不改不删**，是全系统账实相符的"唯一真相"。
///
/// 只存余额的话，一旦账实不符，你只知道"现在是多少"，
/// 不知道"谁改的、什么时候改的、从多少改到多少"。
/// 流水把每次变动的前后快照都记下来，任何差异都能还原。
///
/// 为什么 <see cref="QuantityDelta"/> 用 decimal 而不是 <see cref="Quantity"/>？
/// 因为出库、盘亏是负增量，而 Quantity 明确规定不能为负
/// （那是"库存被减成负数"的第一道防线）。
/// 这里的 -30 表示"现存量减少 30"，是一个带符号的增量，不是"负的库存"。
/// </summary>
public sealed class InventoryTransaction
{
    /// <summary>主键。流水表聚集索引在 OccurredAt 上，主键是非聚集索引。</summary>
    public long Id { get; private set; }

    /// <summary>关联的余额行。余额被清理后流水仍保留，所以可空。</summary>
    public long? BalanceId { get; private set; }

    /// <summary>标签。</summary>
    public long LabelId { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>仓库。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>库区。</summary>
    public long ZoneId { get; private set; }

    /// <summary>货位。</summary>
    public long LocationId { get; private set; }

    /// <summary>批次号。</summary>
    public string? BatchNo { get; private set; }

    /// <summary>变动类型。</summary>
    public StockMoveType MoveType { get; private set; }

    /// <summary>带符号的增量：正数入库，负数出库。</summary>
    public decimal QuantityDelta { get; private set; }

    /// <summary>变动前现存量。</summary>
    public decimal BeforeOnHand { get; private set; }

    /// <summary>变动后现存量。</summary>
    public decimal AfterOnHand { get; private set; }

    /// <summary>来源单据类型（1 收货单 2 拣货单 …）。</summary>
    public byte SourceType { get; private set; }

    /// <summary>来源单号。</summary>
    public string SourceNo { get; private set; } = string.Empty;

    /// <summary>来源行号。</summary>
    public int? SourceLineNo { get; private set; }

    /// <summary>操作人（员工 Id）。</summary>
    public long? OperatorId { get; private set; }

    /// <summary>发生时间（数据库默认值生成）。</summary>
    public DateTime OccurredAt { get; private set; }

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>
    /// 记录一条流水。
    ///
    /// 三处自洽校验都在这里拦：
    /// 1. 增量不能为 0 —— 没变动的流水只会污染追溯链路；
    /// 2. 变动前 + 增量 必须等于 变动后 —— 这是数据库 CHECK 的同一条规则，
    ///    在领域层先拦能给出"哪一步算错了"而不是一串约束名；
    /// 3. 变动后的现存量不能为负 —— 负库存一定是逻辑错，不是业务事实。
    /// </summary>
    public static InventoryTransaction Create(
        long labelId,
        long materialId,
        long warehouseId,
        long zoneId,
        long locationId,
        StockMoveType moveType,
        decimal quantityDelta,
        decimal beforeOnHand,
        byte sourceType,
        string sourceNo,
        long? balanceId = null,
        string? batchNo = null,
        int? sourceLineNo = null,
        long? operatorId = null,
        string? remark = null)
    {
        if (labelId <= 0)
        {
            throw new DomainException("库存流水必须挂标签。");
        }

        if (!Enum.IsDefined(moveType))
        {
            throw new DomainException($"流水类型 {(byte)moveType} 不合法。");
        }

        if (quantityDelta == 0m)
        {
            throw new DomainException("流水增量为 0，没有发生实际变动就不应记流水。");
        }

        var afterOnHand = beforeOnHand + quantityDelta;

        if (afterOnHand < 0m)
        {
            throw new DomainException(
                $"流水记录后现存量将为负数（{beforeOnHand} + {quantityDelta} = {afterOnHand}），属于逻辑错误。");
        }

        if (string.IsNullOrWhiteSpace(sourceNo))
        {
            throw new DomainException("流水必须记录来源单号，否则无法追溯是哪张单动的手。");
        }

        return new InventoryTransaction
        {
            BalanceId = balanceId,
            LabelId = labelId,
            MaterialId = materialId,
            WarehouseId = warehouseId,
            ZoneId = zoneId,
            LocationId = locationId,
            BatchNo = batchNo,
            MoveType = moveType,
            QuantityDelta = quantityDelta,
            BeforeOnHand = beforeOnHand,
            AfterOnHand = afterOnHand,
            SourceType = sourceType,
            SourceNo = sourceNo.Trim(),
            SourceLineNo = sourceLineNo,
            OperatorId = operatorId,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim()
        };
    }
}
