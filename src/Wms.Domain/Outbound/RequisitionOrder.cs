using Wms.Domain.Common;

namespace Wms.Domain.Outbound;

/// <summary>
/// 要料单状态。注意与 <see cref="PickTaskStatus"/> **不是同一套**：
/// 要料单的 1 是"新建"，任务单的 1 是"待领取"。
/// 同一个数字两种含义，是实习项目里真实踩过的坑，所以各自独立定义。
/// </summary>
public enum RequisitionOrderStatus : byte
{
    /// <summary>新建：还没分配库存。</summary>
    Created = 1,

    /// <summary>已分配：库存已锁定，任务单已生成。</summary>
    Allocated = 2,

    /// <summary>拣货中。</summary>
    Picking = 3,

    /// <summary>待发货。</summary>
    ToShip = 4,

    /// <summary>待接收。</summary>
    ToReceive = 5,

    /// <summary>部分接收。</summary>
    PartiallyReceived = 6,

    /// <summary>已完成。</summary>
    Completed = 7
}

/// <summary>要料优先级。数字小的先锁定库存。</summary>
public enum RequisitionPriority : byte
{
    /// <summary>紧急。</summary>
    Urgent = 1,

    /// <summary>普通。</summary>
    Normal = 2,

    /// <summary>低。</summary>
    Low = 3
}

/// <summary>要料单行状态。</summary>
public enum RequisitionLineStatus : byte
{
    /// <summary>待分配。</summary>
    WaitAllocate = 1,

    /// <summary>已分配。</summary>
    Allocated = 2,

    /// <summary>已拣货。</summary>
    Picked = 3,

    /// <summary>已接收。</summary>
    Received = 4
}

/// <summary>
/// 要料单（聚合根）：生产现场向仓库要料。
///
/// 为什么"分配"这个动作必须在单据上留下痕迹？
/// 因为分配就是承诺——系统承诺这批货留给这张单。
/// 如果只在库存表上把 Allocated 加上去，出问题时无法回答
/// "这 30 个是谁占的、能不能释放"，只能靠人工翻日志。
/// </summary>
public sealed class RequisitionOrder : AuditedEntity
{
    private readonly List<RequisitionOrderLine> _lines = [];

    /// <summary>要料单号，全局唯一。</summary>
    public string RequisitionNo { get; private set; } = string.Empty;

    /// <summary>发货仓库。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>需求部门（车间/产线）。</summary>
    public string? RequesterDept { get; private set; }

    /// <summary>申请人。</summary>
    public string? RequesterName { get; private set; }

    /// <summary>需求日期。先到先锁定库存。</summary>
    public DateOnly? RequiredDate { get; private set; }

    /// <summary>优先级。</summary>
    public RequisitionPriority Priority { get; private set; } = RequisitionPriority.Normal;

    /// <summary>单据状态。</summary>
    public RequisitionOrderStatus Status { get; private set; } = RequisitionOrderStatus.Created;

    /// <summary>申请数量合计（由行汇总）。</summary>
    public Quantity TotalRequestedQuantity { get; private set; }

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>明细行。</summary>
    public IReadOnlyCollection<RequisitionOrderLine> Lines => _lines;

    public static RequisitionOrder Create(
        string requisitionNo,
        long warehouseId,
        string? requesterDept = null,
        string? requesterName = null,
        DateOnly? requiredDate = null,
        RequisitionPriority priority = RequisitionPriority.Normal,
        string? remark = null)
    {
        if (string.IsNullOrWhiteSpace(requisitionNo))
        {
            throw new DomainException("要料单号不能为空。");
        }

        if (warehouseId <= 0)
        {
            throw new DomainException("要料单必须指定发货仓库。");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new DomainException($"优先级 {(byte)priority} 不合法，只允许 1~3。");
        }

        return new RequisitionOrder
        {
            RequisitionNo = requisitionNo.Trim(),
            WarehouseId = warehouseId,
            RequesterDept = string.IsNullOrWhiteSpace(requesterDept) ? null : requesterDept.Trim(),
            RequesterName = string.IsNullOrWhiteSpace(requesterName) ? null : requesterName.Trim(),
            RequiredDate = requiredDate,
            Priority = priority,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim(),
            Status = RequisitionOrderStatus.Created
        };
    }

    /// <summary>加明细行。行号自增，汇总同步。</summary>
    public RequisitionOrderLine AddLine(long materialId, string unitCode, Quantity requestedQuantity, string? remark = null)
    {
        if (Status != RequisitionOrderStatus.Created)
        {
            throw new DomainException($"单据已处于 {Status}，不能再加行。");
        }

        var line = RequisitionOrderLine.Create(Id, _lines.Count + 1, materialId, unitCode, requestedQuantity, remark);
        _lines.Add(line);
        TotalRequestedQuantity += requestedQuantity;

        return line;
    }

    /// <summary>按行号取行。</summary>
    public RequisitionOrderLine GetLine(int lineNumber) =>
        _lines.FirstOrDefault(line => line.LineNumber == lineNumber)
        ?? throw new DomainException($"要料单 {RequisitionNo} 没有第 {lineNumber} 行。");

    /// <summary>
    /// 标记已分配：库存已锁定、任务单已生成。
    ///
    /// 只有"每条行都分配到了货"才允许推进 —— 部分分配到一半的单据若标成已分配，
    /// 计划员会以为货齐了，实际缺的那部分永远不会再被跟进。
    /// </summary>
    public void MarkAllocated()
    {
        if (Status != RequisitionOrderStatus.Created)
        {
            throw new DomainException($"单据当前为 {Status}，只有新建状态可以分配。");
        }

        if (_lines.Count == 0)
        {
            throw new DomainException("没有明细行的要料单不能分配。");
        }

        var unallocated = _lines.Where(line => line.AllocatedQuantity.IsZero).ToList();

        if (unallocated.Count > 0)
        {
            throw new DomainException(
                $"以下行没有分配到库存，不能标记单据已分配：第 {string.Join("、", unallocated.Select(x => x.LineNumber))} 行。");
        }

        Status = RequisitionOrderStatus.Allocated;
    }

    /// <summary>
    /// 登记某一行的分配结果（由库存域分配成功后回写）。
    ///
    /// 这里**不**推进单据状态：状态迁移只由 <see cref="MarkAllocated"/> 负责。
    /// 两处都能改状态的话，调用顺序不同就会得到不同结果（曾经因此抛过
    /// "单据当前为 Allocated，只有新建状态可以分配"）—— 状态迁移必须只有一个入口。
    /// </summary>
    public void RecordAllocation(int lineNumber, Quantity allocated) =>
        GetLine(lineNumber).RecordAllocation(allocated);

    /// <summary>
    /// 登记某行已拣货（由拣货任务提交时回写），并推进单据状态：
    /// 全部行都拣完 → 待发货。
    ///
    /// 为什么用行 Id 而不是行号？
    /// 拣货任务只知道它来源的行 Id（生成任务时写入的），并不知道自己是第几行；
    /// 让任务反查行号等于把"行号怎么编排"的知识扩散到出库域之外。
    /// </summary>
    public void RecordPicked(long requisitionOrderLineId, Quantity picked)
    {
        var line = _lines.FirstOrDefault(x => x.Id == requisitionOrderLineId)
            ?? throw new DomainException($"要料单 {RequisitionNo} 中没有行 Id={requisitionOrderLineId}。");

        line.MarkPicked(picked);

        // 第一次拣货就进入「拣货中」，让人一眼看出单据已在执行
        if (Status == RequisitionOrderStatus.Allocated)
        {
            Status = RequisitionOrderStatus.Picking;
        }

        // 全部行都拣完才算待发货：少一行没拣就发出去，现场会缺料。
        //
        // 但只在「已分配 / 拣货中」时推进：单据一旦发货（待接收）或已完成，
        // 后到的拣货回写不能把状态拉回去，否则看板上"待发货"会重新出现，
        // 计划员以为还要再发一次（R09）。
        if (Status is (RequisitionOrderStatus.Allocated or RequisitionOrderStatus.Picking)
            && _lines.All(x => x.Status is RequisitionLineStatus.Picked or RequisitionLineStatus.Received))
        {
            Status = RequisitionOrderStatus.ToShip;
        }
    }

    /// <summary>
    /// 标记已发货：待发货(4) → 待接收(5)。
    ///
    /// 为什么状态必须跟着动？
    /// 发货只改库存（实体仓 → 在途虚仓），单据若停在「待发货」，
    /// 看板上"还等着发"的单里会混进一批已经在路上的 —— 计划员只能靠记忆分辨。
    /// 「待接收(5)」这个状态本来就在枚举里，一直没被使用。
    /// </summary>
    public void MarkShipped()
    {
        if (Status != RequisitionOrderStatus.ToShip)
        {
            throw new DomainException($"单据当前为 {Status}，只有待发货状态可以发货。");
        }

        Status = RequisitionOrderStatus.ToReceive;
    }

    /// <summary>
    /// 释放全部占用：撤销分配，单据回到「新建」。
    ///
    /// 为什么不设一个「已取消」状态？
    /// 因为数据库的 CHECK (Status BETWEEN 1 AND 7) 里没有取消态（1 新建 … 7 已完成）。
    /// 与其偷偷借用一个语义不符的数字，不如让"撤销分配"回到"新建"——
    /// 这样单据还能重新分配，也符合现场"先撤下来、等下批货再发"的实际用法。
    /// </summary>
    public void ReleaseAllocations()
    {
        // 允许「新建」状态也执行：库里可能存在"单据还是新建、但库存已被占用"的历史脏数据，
        // 释放要能把这种状态也修正回来，否则只能靠人工改库。
        if (Status is not (RequisitionOrderStatus.Allocated or RequisitionOrderStatus.Created))
        {
            throw new DomainException($"单据当前为 {Status}，只有新建或已分配状态可以释放占用。");
        }

        foreach (var line in _lines)
        {
            line.ResetAllocation();
        }

        Status = RequisitionOrderStatus.Created;
    }
}

/// <summary>
/// 要料单行。行不独立于单据存在，所以只能由单据创建、经单据回写分配结果。
/// </summary>
public sealed class RequisitionOrderLine
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>所属要料单。</summary>
    public long RequisitionOrderId { get; private set; }

    /// <summary>行号，从 1 开始。</summary>
    public int LineNumber { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>单位。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>申请数量。</summary>
    public Quantity RequestedQuantity { get; private set; }

    /// <summary>已分配数量。</summary>
    public Quantity AllocatedQuantity { get; private set; }

    /// <summary>已拣数量。</summary>
    public Quantity PickedQuantity { get; private set; }

    /// <summary>已接收数量。</summary>
    public Quantity ReceivedQuantity { get; private set; }

    /// <summary>需求日期。</summary>
    public DateOnly? RequiredDate { get; private set; }

    /// <summary>行状态。</summary>
    public RequisitionLineStatus Status { get; private set; } = RequisitionLineStatus.WaitAllocate;

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    internal static RequisitionOrderLine Create(
        long requisitionOrderId,
        int lineNumber,
        long materialId,
        string unitCode,
        Quantity requestedQuantity,
        string? remark)
    {
        if (materialId <= 0)
        {
            throw new DomainException("要料行必须指定物料。");
        }

        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException("要料行必须指定单位。");
        }

        if (requestedQuantity.IsZero || requestedQuantity.IsNegative)
        {
            throw new DomainException("申请数量必须大于 0。");
        }

        return new RequisitionOrderLine
        {
            RequisitionOrderId = requisitionOrderId,
            LineNumber = lineNumber,
            MaterialId = materialId,
            UnitCode = unitCode.Trim(),
            RequestedQuantity = requestedQuantity,
            Status = RequisitionLineStatus.WaitAllocate,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim()
        };
    }

    /// <summary>
    /// 回写分配结果。分配量必须 &gt; 0 且不超过申请量 ——
    /// 超过申请量意味着系统替客户多占了别人的货。
    /// </summary>
    public void RecordAllocation(Quantity allocated)
    {
        if (allocated.IsZero || allocated.IsNegative)
        {
            throw new DomainException("分配数量必须大于 0。");
        }

        if (AllocatedQuantity + allocated > RequestedQuantity)
        {
            throw new DomainException(
                $"分配数量超过申请数量。申请 {RequestedQuantity}，已分配 {AllocatedQuantity}，本次 {allocated}。");
        }

        AllocatedQuantity += allocated;

        if (AllocatedQuantity >= RequestedQuantity)
        {
            Status = RequisitionLineStatus.Allocated;
        }
    }

    /// <summary>
    /// 标记已拣货。拣货任务提交时由用例调用。
    /// 一旦标记，这一行就不能再释放占用了 —— 货已经离开货架。
    /// </summary>
    public void MarkPicked(Quantity picked)
    {
        if (picked.IsZero || picked.IsNegative)
        {
            throw new DomainException("拣货数量必须大于 0。");
        }

        if (picked > RequestedQuantity)
        {
            throw new DomainException($"拣货数量 {picked} 超过申请数量 {RequestedQuantity}。");
        }

        PickedQuantity += picked;
        Status = RequisitionLineStatus.Picked;
    }

    /// <summary>释放分配：分配量归零，行回到待分配。已拣货的行不允许释放。</summary>
    public void ResetAllocation()
    {
        if (Status is RequisitionLineStatus.Picked or RequisitionLineStatus.Received)
        {
            throw new DomainException(
                $"第 {LineNumber} 行已开始拣货（{Status}），不能释放占用；请走退货流程。");
        }

        AllocatedQuantity = Quantity.Zero;
        Status = RequisitionLineStatus.WaitAllocate;
    }
}
