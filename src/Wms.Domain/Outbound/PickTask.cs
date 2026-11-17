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
        string materialCode,
        long zoneId,
        Quantity requiredQty,
        Quantity allocatedQty)
    {
        TaskNo = taskNo;
        RequisitionNo = requisitionNo;
        MaterialCode = materialCode;
        ZoneId = zoneId;
        RequiredQty = requiredQty;
        AllocatedQty = allocatedQty;
        PickedQty = Quantity.Zero;
        Status = PickTaskStatus.WaitClaim;
    }

    public string TaskNo { get; private set; } = string.Empty;

    /// <summary>来源要料单号。任务单永远是某张要料单拆出来的，不能凭空存在。</summary>
    public string RequisitionNo { get; private set; } = string.Empty;

    public string MaterialCode { get; private set; } = string.Empty;

    /// <summary>
    /// 负责库区 Id。任务单按物料所在库区分配给对应人员；
    /// 它同时是 PDA 数据权限的过滤条件 —— 操作员只能看到自己绑定库区的任务。
    /// 用 Id 而不是编码，是为了和数据库外键一致（见 docs/sql/04-outbound.sql）。
    /// </summary>
    public long ZoneId { get; private set; }

    /// <summary>需求数量（要料单上的数量）。</summary>
    public Quantity RequiredQty { get; private set; }

    /// <summary>预留数量（生成任务单时从库存里锁定的量）。</summary>
    public Quantity AllocatedQty { get; private set; }

    /// <summary>已拣数量（扫码累加）。</summary>
    public Quantity PickedQty { get; private set; }

    public PickTaskStatus Status { get; private set; }

    /// <summary>领取人。未领取时为 null。</summary>
    public string? OperatorId { get; private set; }

    public DateTimeOffset? ClaimedAt { get; private set; }

    /// <summary>
    /// 未拣数量 = 需求 - 已拣。派生值不落库，理由同 InventoryBalance.Available。
    /// </summary>
    public Quantity RemainingQty => RequiredQty - PickedQty;

    public static PickTask Create(
        string taskNo,
        string requisitionNo,
        string materialCode,
        long zoneId,
        Quantity requiredQty,
        Quantity allocatedQty)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskNo);
        ArgumentException.ThrowIfNullOrWhiteSpace(requisitionNo);
        ArgumentException.ThrowIfNullOrWhiteSpace(materialCode);

        if (zoneId <= 0)
        {
            throw new DomainException("任务单必须指定负责库区。");
        }

        if (requiredQty.IsZero)
        {
            throw new DomainException("任务单需求数量必须大于 0。");
        }

        // 预留量不能超过需求量：多预留等于把别人的货也占了
        if (allocatedQty > requiredQty)
        {
            throw new DomainException(
                $"预留数量不能超过需求数量。需求 {requiredQty}，预留 {allocatedQty}。");
        }

        return new PickTask(taskNo, requisitionNo, materialCode, zoneId, requiredQty, allocatedQty);
    }

    /// <summary>
    /// 领取任务单：待领取 → 待拣货。
    ///
    /// 这里只允许 WaitClaim 状态，是最关键的一条规则：
    /// 已领取的单被别人再领一次，两个操作员会拣同一批货。
    /// </summary>
    public void Claim(string operatorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operatorId);

        EnsureStatus(PickTaskStatus.WaitClaim, "领取");

        Status = PickTaskStatus.WaitPick;
        OperatorId = operatorId;
        ClaimedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>开始拣货：待拣货 → 拣货中。</summary>
    public void StartPicking()
    {
        EnsureStatus(PickTaskStatus.WaitPick, "开始拣货");
        Status = PickTaskStatus.Picking;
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

        if (PickedQty + quantity > RequiredQty)
        {
            throw new DomainException(
                $"拣货数量超出需求。需求 {RequiredQty}，已拣 {PickedQty}，本次 {quantity}。");
        }

        PickedQty += quantity;
    }

    /// <summary>提交拣货：拣货中 → 待发货。提交时必须至少拣了一点货。</summary>
    public void Submit()
    {
        EnsureStatus(PickTaskStatus.Picking, "提交拣货");

        if (PickedQty.IsZero)
        {
            throw new DomainException("尚未拣任何物料，不能提交。");
        }

        Status = PickTaskStatus.ToShip;

        // 事件只登记，不发出去 —— 真正投递由基础设施层在事务提交后处理（Outbox）
        AddDomainEvent(new PickTaskSubmittedEvent(Id, TaskNo, MaterialCode, PickedQty.Value));
    }

    /// <summary>
    /// 取消：只有还没开始拣货的才能取消。
    /// 已拣过货的单不能取消，只能走退货流程 —— 否则已经发生的库存变动没法追溯。
    /// </summary>
    public void Cancel(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (Status is not (PickTaskStatus.WaitClaim or PickTaskStatus.WaitPick))
        {
            throw new DomainException($"任务单当前为「{Status}」，不允许取消。已开始拣货的单请走退货流程。");
        }

        Status = PickTaskStatus.Cancelled;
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
