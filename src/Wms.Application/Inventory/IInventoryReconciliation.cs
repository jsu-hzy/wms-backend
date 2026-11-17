using Wms.Contracts.Inventory;

namespace Wms.Application.Inventory;

/// <summary>
/// 库存对账：用流水校验余额，回答"库存到底敢不敢信"。
///
/// 为什么需要它？因为余额是派生出来的结果，而流水是事实记录。
/// 一旦有人绕过应用层直接改库、或者某次事务只提交了一半，
/// 余额与流水就会分叉 —— 而这种分叉不会自己报错，
/// 只会在某天盘点时变成一笔谁都解释不了的差异。
///
/// 对账 Job 的价值不是"修数据"，而是**尽早发现分叉**：
/// 差异越新越容易找到原因，拖三个月就只能认账。
/// </summary>
public interface IInventoryReconciliation
{
    /// <summary>执行一次全库对账。</summary>
    Task<ReconciliationReport> ReconcileAsync(CancellationToken cancellationToken);
}
