using Wms.Domain.Common;

namespace Wms.Domain.Inventory;

/// <summary>
/// 库存余额：某个「标签 + 货位 + 状态」组合下，现在有多少货。
///
/// ============================================================
/// 这是整个系统最核心的一个类，也是面试最容易被追问的地方。
/// 只要把三个数量的口径讲清楚，库存类问题基本都能答。
/// ============================================================
///
/// 三个数量，口径必须一次定死（口径错了，后面所有报表都是错的）：
///
///   现存量 OnHand     货位上物理上有多少。只有收货、出库、盘点能改它。
///   分配量 Allocated  已经被单据占用、但还没出库的部分。任务单生成时占用。
///   冻结量 Frozen     质量/人工锁定的部分，不能参与分配。
///
///   可用量 Available = OnHand - Allocated - Frozen
///
/// 常见错误：把「预留库存」直接从 OnHand 里减掉。
/// 后果是「库存查询」显示 70，「可用库存」也显示 70，
/// 但实际货架上有 100 —— 业务方会天天问"我的 30 去哪了"。
/// 正确做法是 OnHand 永远反映物理数量，占用只记在 Allocated 里。
///
/// 为什么以 <see cref="LabelId"/> 为身份、而不是"物料 + 批次"？
/// 因为物理上每托货都是一张标签。同一个物料同一批次可能分成三托、
/// 放在两个货位、一托待检一托可用。按"物料+批次"为身份，
/// 这三种情况会被压成一条记录，移库和部分出库就再也说不清了。
/// </summary>
public sealed class InventoryBalance : AggregateRoot
{
    /// <summary>EF Core 需要无参构造。设为 private 防止业务代码随便 new 一个空库存。</summary>
    private InventoryBalance()
    {
    }

    private InventoryBalance(
        long labelId,
        long materialId,
        long warehouseId,
        long zoneId,
        long locationId,
        string? batchNo,
        InventoryStatus status,
        DateOnly? expiryDate)
    {
        LabelId = labelId;
        MaterialId = materialId;
        WarehouseId = warehouseId;
        ZoneId = zoneId;
        LocationId = locationId;
        BatchNo = batchNo;
        Status = status;
        ExpiryDate = expiryDate;
        OnHand = Quantity.Zero;
        Allocated = Quantity.Zero;
        Frozen = Quantity.Zero;
        InboundAt = DateTime.Now;
    }

    /// <summary>标签（LPN）。本项目不允许"无标签库存"，所以它是必填的身份来源。</summary>
    public long LabelId { get; private set; }

    /// <summary>物料。冗余自标签：库存查询是最高频请求，全走 join 性能不可接受。</summary>
    public long MaterialId { get; private set; }

    /// <summary>仓库。冗余自货位。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>库区。冗余自货位，库区是作业分派与数据权限的最小单位。</summary>
    public long ZoneId { get; private set; }

    /// <summary>货位：库存的物理落点。</summary>
    public long LocationId { get; private set; }

    /// <summary>批次号。不管批次的物料为 null。</summary>
    public string? BatchNo { get; private set; }

    /// <summary>库存状态：可用 / 待检 / 冻结 / 在途。</summary>
    public InventoryStatus Status { get; private set; }

    /// <summary>有效期。冗余自标签，FEFO 排序依赖它。</summary>
    public DateOnly? ExpiryDate { get; private set; }

    /// <summary>上架时间。FIFO 排序依赖它。</summary>
    public DateTime InboundAt { get; private set; }

    /// <summary>现存量：货位上实际有多少。</summary>
    public Quantity OnHand { get; private set; }

    /// <summary>分配量：已被单据占用、尚未出库。</summary>
    public Quantity Allocated { get; private set; }

    /// <summary>冻结量：不可参与分配。</summary>
    public Quantity Frozen { get; private set; }

    /// <summary>
    /// 可用量。注意它是算出来的，不存字段 ——
    /// 存字段就要维护同步，一旦某处忘了更新就永久错位。
    /// 派生值不落库，是消除这类 bug 最省事的办法。
    /// </summary>
    public Quantity Available => OnHand - Allocated - Frozen;

    /// <summary>
    /// 乐观并发令牌。两个用户同时扣同一条库存时，
    /// 后提交的那个会被数据库拒绝（而不是静默覆盖）。
    ///
    /// 这里用 byte[] 而不是 [Timestamp] 特性，
    /// 是为了让 Domain 层不依赖 EF Core（[Timestamp] 属于 EF 的注解体系，
    /// 正确做法是在 Infrastructure 的 IEntityTypeConfiguration 里配置 IsRowVersion）。
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>工厂方法：创建一条新的库存记录（数量为 0，随后由 Increase 写入）。</summary>
    public static InventoryBalance Create(
        long labelId,
        long materialId,
        long warehouseId,
        long zoneId,
        long locationId,
        string? batchNo = null,
        InventoryStatus status = InventoryStatus.Available,
        DateOnly? expiryDate = null)
    {
        if (labelId <= 0)
        {
            throw new DomainException("库存必须挂在标签上：本项目不允许无标签库存。");
        }

        if (materialId <= 0 || warehouseId <= 0 || zoneId <= 0 || locationId <= 0)
        {
            throw new DomainException("库存必须指定物料、仓库、库区与货位。");
        }

        if (!Enum.IsDefined(status))
        {
            throw new DomainException($"库存状态 {(int)status} 不合法，只允许 1~4。");
        }

        return new InventoryBalance(labelId, materialId, warehouseId, zoneId, locationId, batchNo, status, expiryDate);
    }

    /// <summary>
    /// 入库增加现存量。收货、盘盈走这里。
    /// 注意：这里<b>不动</b> Allocated —— 新到的货还没被任何单据占用。
    /// </summary>
    public void Increase(Quantity quantity)
    {
        EnsurePositive(quantity, "入库");
        OnHand += quantity;
    }

    /// <summary>
    /// 分配（预留）库存。要料单生成任务单时调用。
    ///
    /// 为什么必须校验：不校验的话，两张要料单可以各自把同一批货"预留"走，
    /// 到了拣货环节就发现货不够 —— 这就是超卖的根源。
    /// </summary>
    public void Allocate(Quantity quantity)
    {
        EnsurePositive(quantity, "分配");

        if (quantity > Available)
        {
            throw new DomainException(
                $"库存不足，无法分配。物料 {MaterialId} 货位 {LocationId}：" +
                $"可用 {Available}，申请 {quantity}。");
        }

        Allocated += quantity;
    }

    /// <summary>释放分配量。任务单取消、要料单撤销时调用。</summary>
    public void Release(Quantity quantity)
    {
        EnsurePositive(quantity, "释放");

        if (quantity > Allocated)
        {
            throw new DomainException(
                $"释放数量超过已分配数量。物料 {MaterialId} 货位 {LocationId}：" +
                $"已分配 {Allocated}，申请释放 {quantity}。");
        }

        Allocated -= quantity;
    }

    /// <summary>
    /// 拣货出库：现存量与分配量同时减少。
    ///
    /// 要求 quantity &lt;= Allocated 是一个<b>业务约束</b>：
    /// 必须先经过「分配」才能「出库」。直接扣现存量会绕过预留检查，
    /// 等于把超卖的口子重新打开。
    /// </summary>
    public void IssueOut(Quantity quantity)
    {
        EnsurePositive(quantity, "出库");

        if (quantity > Allocated)
        {
            throw new DomainException(
                $"出库数量超过已分配数量，说明没有走分配流程。物料 {MaterialId}：" +
                $"已分配 {Allocated}，出库 {quantity}。");
        }

        OnHand -= quantity;
        Allocated -= quantity;
    }

    /// <summary>
    /// 直接减少现存量，不涉及分配量。用于拒收退回、报废这类
    /// 「本来就没走预留流程」的场景。
    /// </summary>
    public void Decrease(Quantity quantity)
    {
        EnsurePositive(quantity, "扣减");

        if (quantity > OnHand)
        {
            throw new DomainException(
                $"扣减数量超过现存量。物料 {MaterialId} 货位 {LocationId}：" +
                $"现存 {OnHand}，扣减 {quantity}。");
        }

        OnHand -= quantity;
    }

    /// <summary>
    /// 盘点调整。delta 可正可负 —— 盘盈为正，盘亏为负。
    ///
    /// 参数用 decimal 而不是 Quantity，因为 Quantity 不允许负数，
    /// 而盘亏本身就是一个负数增量。这里用「带符号的增量」表达更自然。
    /// </summary>
    public void AdjustByStocktake(decimal delta)
    {
        if (delta == 0m)
        {
            return;
        }

        var newOnHand = OnHand.Value + delta;
        if (newOnHand < 0m)
        {
            throw new DomainException(
                $"盘点调整后现存量为负数，请先检查数据。物料 {MaterialId}：" +
                $"现存 {OnHand}，调整 {delta}。");
        }

        OnHand = Quantity.Of(newOnHand);
    }

    private static void EnsurePositive(Quantity quantity, string action)
    {
        if (quantity.IsZero)
        {
            throw new DomainException($"{action}数量必须大于 0。");
        }
    }
}
