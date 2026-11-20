using Wms.Domain.Common;

namespace Wms.Domain.Stocktake;

/// <summary>
/// 盘点任务：一张计划按库区/货位拆出来的作业单元，分给具体的人去盘。
///
/// 为什么要按库区拆？
/// 因为盘点一定是分片进行的：一个仓几千个货位不可能一个人盘完，
/// 而按库区分片天然对应"谁负责哪个区"，也便于把差异定位到具体责任人。
/// </summary>
public sealed class StocktakeTask
{
    private readonly List<StocktakeLine> _lines = [];

    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>所属盘点计划。</summary>
    public long StocktakePlanId { get; private set; }

    /// <summary>任务号。</summary>
    public string TaskNo { get; private set; } = string.Empty;

    /// <summary>负责库区。</summary>
    public long ZoneId { get; private set; }

    /// <summary>限定货位（为空表示整个库区）。</summary>
    public long? LocationId { get; private set; }

    /// <summary>盘点人。</summary>
    public long? AssigneeId { get; private set; }

    /// <summary>任务状态。</summary>
    public StocktakeTaskStatus Status { get; private set; } = StocktakeTaskStatus.WaitCount;

    /// <summary>开始时间。</summary>
    public DateTime? StartedAt { get; private set; }

    /// <summary>完成时间。</summary>
    public DateTime? CompletedAt { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>盘点明细。</summary>
    public IReadOnlyCollection<StocktakeLine> Lines => _lines;

    internal static StocktakeTask Create(
        long stocktakePlanId,
        string taskNo,
        long zoneId,
        long? locationId = null,
        long? assigneeId = null)
    {
        if (string.IsNullOrWhiteSpace(taskNo))
        {
            throw new DomainException("盘点任务号不能为空。");
        }

        if (zoneId <= 0)
        {
            throw new DomainException("盘点任务必须指定库区。");
        }

        return new StocktakeTask
        {
            StocktakePlanId = stocktakePlanId,
            TaskNo = taskNo.Trim(),
            ZoneId = zoneId,
            LocationId = locationId,
            AssigneeId = assigneeId,
            Status = StocktakeTaskStatus.WaitCount
        };
    }

    /// <summary>
    /// 加盘点行（由"生成快照"的用例调用）。
    /// 公开是因为用例在 Infrastructure 程序集里；单据本身仍不允许外部随意加行 ——
    /// 只有计划处于新建状态时才能生成快照。
    /// </summary>
    public StocktakeLine AddLine(
        long? balanceId,
        long? labelId,
        long materialId,
        long locationId,
        string unitCode,
        string? batchNo,
        Quantity bookQuantity,
        DateTime snapshotAt)
    {
        var line = StocktakeLine.Create(
            Id,
            balanceId,
            labelId,
            materialId,
            locationId,
            unitCode,
            batchNo,
            bookQuantity,
            snapshotAt);

        _lines.Add(line);
        return line;
    }

    /// <summary>开始作业：待盘点 → 盘点中。</summary>
    internal void Start(DateTime now)
    {
        if (Status != StocktakeTaskStatus.WaitCount)
        {
            return;
        }

        Status = StocktakeTaskStatus.Counting;
        StartedAt = now;
    }

    /// <summary>完成：全部行都已录数才能完成。</summary>
    internal void Complete(DateTime now)
    {
        if (Status == StocktakeTaskStatus.Completed)
        {
            return;
        }

        if (_lines.Any(line => line.CountedQuantity is null))
        {
            throw new DomainException($"任务 {TaskNo} 还有未录入实盘数的行，不能完成。");
        }

        Status = StocktakeTaskStatus.Completed;
        CompletedAt = now;
    }
}
