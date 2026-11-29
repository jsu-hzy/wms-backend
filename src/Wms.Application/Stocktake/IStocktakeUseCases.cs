using Wms.Contracts.Stocktake;

namespace Wms.Application.Stocktake;

/// <summary>
/// 盘点用例：建计划（打快照）→ 开始 → 录入实盘 → 过账。
///
/// 与旧的"即时录入并过账"相比，多出来的核心是**快照**：
/// 建计划时把账面数量固化下来，之后无论库存怎么变，差异都按快照算。
/// 没有快照的动态盘点，等于拿"现在的账"比"刚才的实盘"，差异必然失真。
/// </summary>
public interface IStocktakeUseCases
{
    /// <summary>建盘点计划并按库区生成任务与明细快照，返回计划 Id。</summary>
    Task<long> CreatePlanAsync(CreateStocktakePlanRequest request, CancellationToken cancellationToken);

    /// <summary>开始盘点（新建 → 进行中）。</summary>
    Task StartAsync(long planId, CancellationToken cancellationToken);

    /// <summary>录入实盘数量。</summary>
    Task RecordCountAsync(long planId, RecordCountRequest request, CancellationToken cancellationToken);

    /// <summary>录入账外货（账面没有但实物盘到的行）。</summary>
    Task<long> AddUnbookedLineAsync(long planId, AddStocktakeLineRequest request, CancellationToken cancellationToken);

    /// <summary>复盘某行实盘数。</summary>
    Task RecheckAsync(long planId, long lineId, RecheckRequest request, CancellationToken cancellationToken);

    /// <summary>过账：按实盘差异调整库存，并把计划置为已完成。</summary>
    Task<StocktakePostResultDto> PostAsync(long planId, CancellationToken cancellationToken);

    /// <summary>计划列表（不含明细）。</summary>
    Task<IReadOnlyList<StocktakePlanDto>> ListAsync(byte? status, int take, CancellationToken cancellationToken);

    /// <summary>计划详情（含任务与明细）。</summary>
    Task<StocktakePlanDto?> GetAsync(long planId, CancellationToken cancellationToken);
}
