using Wms.Domain.Common;

namespace Wms.Domain.Outbound;

/// <summary>
/// 拣货任务单：要料单按物料行拆出来的最小作业单元，一张单对应一个物料、一个库区。
///
/// ============================================================
/// 这个类是「业务规则内聚」的样板，也是面试可以展开讲的点。
/// ============================================================
///
/// 反面写法（培训班三层架构里很常见）：
///
///     // Controller 或 Service 里
///     if (task.Status != PickTaskStatus.WaitClaim)
///         return BadRequest("任务单状态不正确");
///     task.Status = PickTaskStatus.WaitPick;
///     db.SaveChanges();
///
/// 问题：这段规则只存在于「这一个入口」。
/// 后台任务、导入工具、PDA 接口如果各自实现一遍，就会有三种判断、三种提示语，
/// 而且以后业务改成"允许管理员强制领取"，你要去搜全项目找这些 if。
///
/// 现在的写法：规则写在 <see cref="Claim"/> 里，任何调用方都绕不过去。
/// 判断标准一句话：<b>把 Controller 全删掉，业务规则还在不在？</b>
///
/// 字段口径与 `docs/sql/04-outbound.sql` 的 dbo.PickTask 一一对应：
/// 物料/仓库/库区/领取人一律用 Id，单位用编码（与主数据同为编码主键）。
/// </summary>
public sealed class PickTask : AggregateRoot
{
    /// <summary>EF Core 物化用。</summary>
    private PickTask()
    {
    }

    private PickTask(
        string taskNo,
        string requisitionNo,
        long? requisitionOrderLineId,
        int? requisitionOrderLineNo,
        long warehouseId,
        long zoneId,
        long materialId,
        string unitCode,
        Quantity requiredQuantity,
        Quantity allocatedQuantity)
    {
        TaskNo = taskNo;
        RequisitionNo = requisitionNo;
        RequisitionOrderLineId = requisitionOrderLineId;
        RequisitionOrderLineNo = requisitionOrderLineNo;
        WarehouseId = warehouseId;
        ZoneId = zoneId;
        MaterialId = materialId;
        UnitCode = unitCode;
        RequiredQuantity = requiredQuantity;
        AllocatedQuantity = allocatedQuantity;
        PickedQuantity = Quantity.Zero;
        Status = PickTaskStatus.WaitClaim;
    }

    /// <summary>任务单号，全局唯一。</summary>
    public string TaskNo { get; private set; } = string.Empty;

    /// <summary>来源要料单号。任务单永远是某张要料单拆出来的，不能凭空存在。</summary>
    public string RequisitionNo { get; private set; } = string.Empty;

    /// <summary>来源要料行（用于回写要料单的汇总进度）。</summary>
    public long? RequisitionOrderLineId { get; private set; }

    /// <summary>
    /// 来源要料行号（1 起）。
    ///
    /// 为什么任务单需要行号，而不只是行 Id？
    /// 库存占用的来源标识是「单号 + 行号」（`InventoryAllocation.SourceLineNo`），
    /// 扣减时必须用行号去匹配 —— 只按单号匹配会让同一张单的多行互相吃占用，
    /// 表现为"拣 A 料却扣了 B 料的库存"（R01）。
    /// </summary>
    public int? RequisitionOrderLineNo { get; private set; }

    /// <summary>拣货起始仓库。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>
    /// 负责库区。任务单按物料所在库区分配给对应人员；
    /// 它同时是 PDA 数据权限的过滤条件 —— 操作员只能看到自己绑定库区的任务。
    /// </summary>
    public long ZoneId { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>单位（编码主键，与主数据一致）。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>需求数量（要料单上的数量）。</summary>
    public Quantity RequiredQuantity { get; private set; }

    /// <summary>预留数量（生成任务单时从库存里锁定的量）。</summary>
    public Quantity AllocatedQuantity { get; private set; }

    /// <summary>已拣数量（扫码累加）。</summary>
    public Quantity PickedQuantity { get; private set; }

    /// <summary>任务状态。</summary>
    public PickTaskStatus Status { get; private set; }

    /// <summary>领取人（员工 Id）。未领取时为 null。</summary>
    public long? OperatorId { get; private set; }

    /// <summary>领取时间。</summary>
    public DateTime? ClaimedAt { get; private set; }

    /// <summary>提交时间。</summary>
    public DateTime? SubmittedAt { get; private set; }

    /// <summary>取消原因。取消必须留原因，否则事后无法判断是缺料还是单录错。</summary>
    public string? CancelReason { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>最后修改时间。状态迁移时更新。</summary>
    public DateTime? UpdatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>
    /// 未拣数量 = 需求 - 已拣。派生值不落库，理由同 InventoryBalance.Available。
    /// </summary>
    public Quantity RemainingQuantity => RequiredQuantity - PickedQuantity;

    public static PickTask Create(
        string taskNo,
        string requisitionNo,
        long warehouseId,
        long zoneId,
        long materialId,
        string unitCode,
        Quantity requiredQuantity,
        Quantity allocatedQuantity,
        long? requisitionOrderLineId = null,
        int? requisitionOrderLineNo = null)
    {
        if (string.IsNullOrWhiteSpace(taskNo))
        {
            throw new DomainException("任务单号不能为空。");
        }

        if (string.IsNullOrWhiteSpace(requisitionNo))
        {
            throw new DomainException("拣货任务必须来源于某张要料单。");
        }

        if (warehouseId <= 0 || zoneId <= 0)
        {
            throw new DomainException("任务单必须指定仓库与负责库区。");
        }

        if (materialId <= 0)
        {
            throw new DomainException("任务单必须指定物料。");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException("任务单必须指定单位。");
        }

        if (requiredQuantity.IsZero)
        {
            throw new DomainException("任务单需求数量必须大于 0。");
        }

        // 预留量不能超过需求量：多预留等于把别人的货也占了
        if (allocatedQuantity > requiredQuantity)
        {
            throw new DomainException(
                $"预留数量不能超过需求数量。需求 {requiredQuantity}，预留 {allocatedQuantity}。");
        }

        return new PickTask(
            taskNo.Trim(),
            requisitionNo.Trim(),
            requisitionOrderLineId,
            requisitionOrderLineNo,
            warehouseId,
            zoneId,
            materialId,
            unitCode.Trim(),
            requiredQuantity,
            allocatedQuantity);
    }

    /// <summary>
    /// 领取任务单：待领取 → 待拣货。
    ///
    /// 这里只允许 WaitClaim 状态，是最关键的一条规则：
    /// 已领取的单被别人再领一次，两个操作员会拣同一批货。
    /// </summary>
    public void Claim(long operatorId)
    {
        if (operatorId <= 0)
        {
            throw new DomainException("领取任务必须指定操作员。");
        }

        EnsureStatus(PickTaskStatus.WaitClaim, "领取");

        Status = PickTaskStatus.WaitPick;
        OperatorId = operatorId;
        ClaimedAt = DateTime.Now;
        UpdatedAt = DateTime.Now;
    }

    /// <summary>开始拣货：待拣货 → 拣货中。</summary>
    public void StartPicking()
    {
        EnsureStatus(PickTaskStatus.WaitPick, "开始拣货");
        Status = PickTaskStatus.Picking;
        UpdatedAt = DateTime.Now;
    }

    /// <summary>
    /// 扫码拣货：累加已拣数量，并校验不超需求。
    ///
    /// 注意这里只做「数量」层面的校验。
    /// 「这个标签是不是目标物料」「是否过期」「是否推荐库位」属于触达实物时才有的校验，
    /// 需要查标签表，所以放在应用层（配合领域服务），不塞进这个实体。
    /// 这是"领域层只管自己的不变量，不查外部数据"的边界。
    /// </summary>
    public void Scan(Quantity quantity)
    {
        EnsureStatus(PickTaskStatus.Picking, "扫码拣货");

        if (quantity.IsZero)
        {
            throw new DomainException("扫码数量必须大于 0。");
        }

        if (PickedQuantity + quantity > RequiredQuantity)
        {
            throw new DomainException(
                $"拣货数量超出需求。需求 {RequiredQuantity}，已拣 {PickedQuantity}，本次 {quantity}。");
        }

        PickedQuantity += quantity;
        UpdatedAt = DateTime.Now;
    }

    /// <summary>提交拣货：拣货中 → 待发货。提交时必须至少拣了一点货。</summary>
    public void Submit()
    {
        EnsureStatus(PickTaskStatus.Picking, "提交拣货");

        if (PickedQuantity.IsZero)
        {
            throw new DomainException("尚未拣任何物料，不能提交。");
        }

        Status = PickTaskStatus.ToShip;
        SubmittedAt = DateTime.Now;
        UpdatedAt = DateTime.Now;

        // 事件只登记，不发出去 —— 真正投递由基础设施层在事务提交后处理（Outbox）
        AddDomainEvent(new PickTaskSubmittedEvent(Id, TaskNo, MaterialId, PickedQuantity.Value));
    }

    /// <summary>
    /// 取消：只有还没开始拣货的才能取消。
    /// 已拣过货的单不能取消，只能走退货流程 —— 否则已经发生的库存变动没法追溯。
    /// </summary>
    public void Cancel(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("取消任务必须填写原因。");
        }

        if (Status is not (PickTaskStatus.WaitClaim or PickTaskStatus.WaitPick))
        {
            throw new DomainException($"任务单当前为「{Status}」，不允许取消。已开始拣货的单请走退货流程。");
        }

        Status = PickTaskStatus.Cancelled;
        CancelReason = reason.Trim();
        UpdatedAt = DateTime.Now;
    }

    /// <summary>
    /// 状态白名单校验，集中一处。
    ///
    /// 好处：所有方法用同一套提示语格式，改一处全生效；
    /// 也不用每个方法自己拼字符串，减少抄错的概率。
    /// </summary>
    private void EnsureStatus(PickTaskStatus expected, string action)
    {
        if (Status != expected)
        {
            throw new DomainException(
                $"任务单 {TaskNo} 当前状态为「{Status}」，无法执行「{action}」操作（要求状态为「{expected}」）。");
        }
    }
}
