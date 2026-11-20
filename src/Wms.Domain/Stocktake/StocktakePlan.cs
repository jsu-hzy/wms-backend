using Wms.Domain.Common;

namespace Wms.Domain.Stocktake;

/// <summary>
/// 盘点计划（聚合根）：一次盘点的完整记录。
///
/// 为什么盘点必须有"单"，不能像最开始那样在页面上临时录数就过账？
/// 1. 没有单据就没有历史：上个月盘出过什么差异、谁盘的，全查不到；
/// 2. 没有快照差异会算错：动态盘点期间有出入库，拿"当前现存"当账面数是假的；
/// 3. 不能中途保存：关掉浏览器，盘了半天的数据就没了。
/// </summary>
public sealed class StocktakePlan : AuditedEntity
{
    private readonly List<StocktakeTask> _tasks = [];

    /// <summary>计划单号。</summary>
    public string PlanNo { get; private set; } = string.Empty;

    /// <summary>计划名称。</summary>
    public string? PlanName { get; private set; }

    /// <summary>盘点仓库。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>限定库区（为空表示整仓）。</summary>
    public long? ZoneId { get; private set; }

    /// <summary>盘点方式。</summary>
    public StocktakeMode StocktakeMode { get; private set; } = StocktakeMode.Dynamic;

    /// <summary>是否盲盘：盲盘不显示账面数，防止"照着账面抄"。</summary>
    public bool BlindCount { get; private set; }

    /// <summary>计划状态。</summary>
    public StocktakePlanStatus Status { get; private set; } = StocktakePlanStatus.Created;

    /// <summary>计划日期。</summary>
    public DateOnly PlannedDate { get; private set; }

    /// <summary>开始时间。</summary>
    public DateTime? StartedAt { get; private set; }

    /// <summary>完成时间。</summary>
    public DateTime? CompletedAt { get; private set; }

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>盘点任务。</summary>
    public IReadOnlyCollection<StocktakeTask> Tasks => _tasks;

    /// <summary>全部盘点行（跨任务汇总，过账与统计都按它算）。</summary>
    public IEnumerable<StocktakeLine> AllLines => _tasks.SelectMany(task => task.Lines);

    public static StocktakePlan Create(
        string planNo,
        long warehouseId,
        DateOnly plannedDate,
        StocktakeMode mode = StocktakeMode.Dynamic,
        bool blindCount = false,
        string? planName = null,
        long? zoneId = null,
        string? remark = null)
    {
        if (string.IsNullOrWhiteSpace(planNo))
        {
            throw new DomainException("盘点计划单号不能为空。");
        }

        if (warehouseId <= 0)
        {
            throw new DomainException("盘点计划必须指定仓库。");
        }

        if (!Enum.IsDefined(mode))
        {
            throw new DomainException($"盘点方式 {(byte)mode} 不合法，只允许 1(静态)/2(动态)。");
        }

        return new StocktakePlan
        {
            PlanNo = planNo.Trim(),
            WarehouseId = warehouseId,
            PlannedDate = plannedDate,
            StocktakeMode = mode,
            BlindCount = blindCount,
            PlanName = string.IsNullOrWhiteSpace(planName) ? null : planName.Trim(),
            ZoneId = zoneId,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim(),
            Status = StocktakePlanStatus.Created
        };
    }

    /// <summary>加盘点任务（生成快照时按库区调用）。</summary>
    public StocktakeTask AddTask(string taskNo, long zoneId, long? locationId = null, long? assigneeId = null)
    {
        if (Status != StocktakePlanStatus.Created)
        {
            throw new DomainException($"计划当前为 {Status}，只有新建状态可以生成任务。");
        }

        var task = StocktakeTask.Create(Id, taskNo, zoneId, locationId, assigneeId);
        _tasks.Add(task);
        return task;
    }

    /// <summary>开始盘点：新建 → 进行中。</summary>
    public void Start(DateTime now)
    {
        if (Status != StocktakePlanStatus.Created)
        {
            throw new DomainException($"计划当前为 {Status}，只有新建状态可以开始。");
        }

        if (_tasks.Count == 0)
        {
            throw new DomainException("没有盘点任务（可能该仓库/库区没有库存），无法开始。");
        }

        Status = StocktakePlanStatus.InProgress;
        StartedAt = now;

        foreach (var task in _tasks)
        {
            task.Start(now);
        }
    }

    /// <summary>
    /// 完成盘点：进行中 → 已完成。
    /// 要求每个任务的所有行都录了实盘数 —— 漏盘的行按"账面等于实盘"处理是自欺欺人。
    /// </summary>
    public void Complete(DateTime now)
    {
        if (Status != StocktakePlanStatus.InProgress)
        {
            throw new DomainException($"计划当前为 {Status}，只有进行中可以完成。");
        }

        foreach (var task in _tasks)
        {
            task.Complete(now);
        }

        Status = StocktakePlanStatus.Completed;
        CompletedAt = now;
    }

    /// <summary>取消计划：未开始的可以直接取消；进行中取消会丢掉已盘数据，因此禁止。</summary>
    public void Cancel()
    {
        if (Status != StocktakePlanStatus.Created)
        {
            throw new DomainException($"计划当前为 {Status}，只有新建状态可以取消。进行中的计划请先完成。");
        }

        Status = StocktakePlanStatus.Cancelled;
    }

    /// <summary>按行 Id 找行，找不到抛业务异常。</summary>
    public StocktakeLine GetLine(long lineId) =>
        AllLines.FirstOrDefault(line => line.Id == lineId)
        ?? throw new DomainException($"盘点计划 {PlanNo} 中没有行 Id={lineId}。");
}
