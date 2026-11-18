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

    /// <summary>拣货任务列表，可按状态与库区筛选。</summary>
    Task<IReadOnlyList<PickTaskDto>> ListPickTasksAsync(
        byte? status,
        long? zoneId,
        int take,
        CancellationToken cancellationToken);
}
