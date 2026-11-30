namespace Wms.Application.Inventory;

/// <summary>
/// 每日维护用例：对账 + 日结快照。
///
/// 调度与执行分开，测试可以直接调 <see cref="RunOnceAsync"/>，
/// 不需要启动后台服务或等待时钟。
/// </summary>
public interface IDailyMaintenance
{
    /// <summary>跑一次维护：对账 + 日结快照。同一天可重复调用，结果不变。</summary>
    Task<DailyMaintenanceResult> RunOnceAsync(DateOnly date, CancellationToken cancellationToken);
}

/// <summary>一次维护的结果摘要。</summary>
public sealed record DailyMaintenanceResult(
    int ComparedGroups,
    int MismatchCount,
    int SnapshotRowsWritten,
    bool AuditWritten);
