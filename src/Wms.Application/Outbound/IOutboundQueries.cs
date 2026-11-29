using Wms.Contracts.Common;
using Wms.Contracts.Outbound;

namespace Wms.Application.Outbound;

/// <summary>
/// 出库域读模型：要料单列表与拣货任务列表。
///
/// 为什么列表要按库区过滤（可选）？
/// PDA 的数据权限就是"只看自己绑定库区的任务"，这个参数是权限的落点。
/// 现在由前端显式指定，M3 的权限体系接入后应由令牌里的库区绑定自动注入。
/// </summary>
public interface IOutboundQueries
{
    /// <summary>要料单列表，可按状态筛选。</summary>
    Task<IReadOnlyList<RequisitionDto>> ListRequisitionsAsync(
        byte? status,
        int take,
        CancellationToken cancellationToken);

    /// <summary>拣货任务列表，按员工可作业库区与可选状态/库区筛选。</summary>
    Task<IReadOnlyList<PickTaskDto>> ListPickTasksAsync(
        byte? status,
        long? zoneId,
        IReadOnlyCollection<long> allowedZoneIds,
        int take,
        CancellationToken cancellationToken);

    /// <summary>拣货任务分页列表：返回总条数与当前页，支持翻页不重叠。</summary>
    Task<PagedResult<PickTaskDto>> ListPickTasksPagedAsync(
        byte? status,
        long? zoneId,
        IReadOnlyCollection<long> allowedZoneIds,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    /// <summary>取任务所属库区，供领取前做越权校验。</summary>
    Task<long?> GetPickTaskZoneIdAsync(long taskId, CancellationToken cancellationToken);
}
