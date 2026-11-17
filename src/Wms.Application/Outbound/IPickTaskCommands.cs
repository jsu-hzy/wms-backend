namespace Wms.Application.Outbound;

/// <summary>
/// 拣货作业用例：领取 → 扫码 → 提交。
///
/// 状态迁移全部在 <c>PickTask</c> 聚合里，这里只负责取数据、调领域方法、落库，
/// 以及在"提交"时通知库存域扣减。
/// </summary>
public interface IPickTaskCommands
{
    /// <summary>领取任务（待领取 → 待拣货）。</summary>
    Task ClaimAsync(long id, long operatorId, CancellationToken cancellationToken);

    /// <summary>开始拣货（待拣货 → 拣货中）。到货位后才开始，所以与领取分开。</summary>
    Task StartPickingAsync(long id, CancellationToken cancellationToken);

    /// <summary>扫码拣货（累加已拣数量，不超需求）。</summary>
    Task ScanAsync(long id, decimal quantity, CancellationToken cancellationToken);

    /// <summary>
    /// 提交拣货：扣减库存并推进任务到待发货。
    /// 库存扣减失败时不提交任务 —— 宁可任务停在拣货中，也不能出现"任务已完成、货没出库"。
    /// </summary>
    Task SubmitAsync(long id, CancellationToken cancellationToken);
}
