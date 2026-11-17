using Wms.Contracts.Outbound;

namespace Wms.Application.Outbound;

/// <summary>
/// 要料单写用例。
/// </summary>
public interface IRequisitionCommands
{
    /// <summary>
    /// 新建要料单并立即分配库存。
    ///
    /// 为什么建单和分配放在一个用例里？
    /// 因为只建单不分配的单据在现场没有意义（计划员建完就得立刻看能不能满足），
    /// 而分两步会留下大量"新建但永远没分配"的僵尸单据。
    /// </summary>
    Task<long> CreateAsync(CreateRequisitionRequest request, CancellationToken cancellationToken);

    /// <summary>按 Id 取详情。</summary>
    Task<RequisitionDto?> GetAsync(long id, CancellationToken cancellationToken);

    /// <summary>
    /// 释放占用：撤销分配、单据回到「新建」。
    /// 已开始拣货的行不允许释放（货已经动了，只能走退货）。
    /// </summary>
    Task ReleaseAsync(long id, CancellationToken cancellationToken);

    /// <summary>发货：把已拣出的货转入在途虚仓（同单不可重复发货）。</summary>
    Task ShipAsync(long id, CancellationToken cancellationToken);
}
