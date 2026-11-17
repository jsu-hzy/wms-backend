using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData;

/// <summary>单位换算查询。</summary>
public interface IUnitConversionQueries
{
    /// <summary>按物料查换算规则；不传物料则返回全部（主数据量小）。</summary>
    Task<IReadOnlyList<UnitConversionDto>> ListAsync(long? materialId, CancellationToken cancellationToken);
}

/// <summary>
/// 单位换算写用例。
///
/// 注意这里**有** Delete，而其它主数据没有 —— 这是有意为之的例外：
/// 换算规则表没有 IsActive 列（配置型数据，不需要软删除语义），
/// 而且录错的换算率会污染之后所有换算，必须能彻底移除。
/// 删除时要提醒调用方：历史库存已经按旧换算率落过账，改规则不会追溯修正。
/// </summary>
public interface IUnitConversionCommands
{
    /// <summary>新建换算规则，返回 Id。</summary>
    Task<long> CreateAsync(CreateUnitConversionRequest request, CancellationToken cancellationToken);

    /// <summary>修改换算率。</summary>
    Task UpdateAsync(long id, UpdateUnitConversionRequest request, CancellationToken cancellationToken);

    /// <summary>删除换算规则（配置纠错用，不用于停用）。</summary>
    Task DeleteAsync(long id, CancellationToken cancellationToken);
}
