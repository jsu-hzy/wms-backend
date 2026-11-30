using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wms.Application.Inventory;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.Inventory;

namespace Wms.Infrastructure.Persistence.Maintenance;

/// <summary>
/// 每日维护实现：对账 + 日结快照。
///
/// 对账发现差异时只告警、写审计，绝不修改余额。
/// 自动修会销毁证据，而且修复逻辑本身可能就是错的；现场必须留给人判断。
/// </summary>
internal sealed class DailyMaintenanceRunner(
    IInventoryReconciliation reconciliation,
    IInventorySnapshotWriter snapshots,
    InventoryDbContext db,
    ILogger<DailyMaintenanceRunner> logger) : IDailyMaintenance
{
    public async Task<DailyMaintenanceResult> RunOnceAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var report = await reconciliation.ReconcileAsync(cancellationToken);
        var snapshotRows = await snapshots.WriteAsync(date, warehouseId: null, zoneIds: null, cancellationToken);

        var auditWritten = false;

        if (report.MismatchCount > 0)
        {
            logger.LogError(
                "库存对账不一致：组数={Groups} 差异={MismatchCount} 差额合计={Difference}",
                report.ComparedGroups,
                report.MismatchCount,
                report.TotalOnHand - report.TotalTransactionDelta);

            var dateKey = date.ToString("yyyy-MM-dd");
            var alreadyAudited = await db.AuditLogs.AnyAsync(
                x => x.EntityName == "InventoryReconciliation" && x.EntityId == dateKey,
                cancellationToken);

            if (!alreadyAudited)
            {
                // 只保留前 50 条明细，避免单条 nvarchar(max) 被大量差异写爆；
                // 总数单独保留，仍然能判断异常规模。
                var summary = JsonSerializer.Serialize(new
                {
                    Total = report.MismatchCount,
                    Items = report.Mismatches.Take(50)
                });

                db.AuditLogs.Add(AuditLog.Create(
                    entityName: "InventoryReconciliation",
                    entityId: dateKey,
                    actionType: AuditActionType.Insert,
                    oldValue: null,
                    newValue: summary,
                    operatorId: null,
                    operatorName: "system",
                    ipAddress: null,
                    occurredAt: DateTime.Now));

                auditWritten = true;
            }
        }
        else
        {
            logger.LogInformation(
                "每日维护完成：对账组数={Groups} 快照新增={SnapshotRows}",
                report.ComparedGroups,
                snapshotRows);
        }

        await db.SaveChangesAsync(cancellationToken);

        return new DailyMaintenanceResult(
            report.ComparedGroups,
            report.MismatchCount,
            snapshotRows,
            auditWritten);
    }
}
