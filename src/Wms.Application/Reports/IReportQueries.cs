using Wms.Contracts.Reports;

namespace Wms.Application.Reports;

/// <summary>
/// 报表查询。
///
/// 硬约束：**只查 vw_ 视图，不 join 业务表**（docs/01 §3.3）。
/// 这条约束的价值在改表那天体现：业务表加个字段、改个类型，报表一行不用动；
/// 反过来，报表直连业务表的话，改表就是几十个查询同时崩，而且崩在运行期。
///
/// 接口里没有任何写方法，也不接受任意 SQL —— 报表是只读视图的投影，
/// 不给它"顺手改点数据"的能力。
/// </summary>
public interface IReportQueries
{
    /// <summary>库存现存量（按物料 × 仓库 × 状态）。</summary>
    Task<IReadOnlyList<InventoryOnHandRow>> InventoryOnHandAsync(CancellationToken cancellationToken);

    /// <summary>库存流水日报（最近 N 天）。</summary>
    Task<IReadOnlyList<InventoryDailyRow>> TransactionDailyAsync(int days, CancellationToken cancellationToken);

    /// <summary>拣货任务进度（按库区 × 状态）。</summary>
    Task<IReadOnlyList<PickProgressRow>> PickProgressAsync(CancellationToken cancellationToken);
}
