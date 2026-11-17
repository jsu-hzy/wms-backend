using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData;

/// <summary>
/// 物料写用例。
///
/// 为什么写操作只暴露这三个方法，没有 Delete？
/// 主数据不做物理删除（AGENTS.md §9）。停用用 <see cref="SetActiveAsync"/>，
/// 历史单据和库存流水还要靠这条记录显示物料名称。
///
/// 为什么返回 long 而不是完整 DTO？
/// 创建后前端一般只需要拿 Id 去跳详情页。返回整个对象会让调用方多依赖一份形状，
/// 也给"顺手在返回里多塞几个字段"开了口子。
/// </summary>
public interface IMaterialCommands
{
    /// <summary>新建物料，返回新 Id。编码重复、单位不存在、效期未开批次都会被拦下。</summary>
    Task<long> CreateAsync(CreateMaterialRequest request, CancellationToken cancellationToken);

    /// <summary>修改物料。物料不存在时抛出业务异常。</summary>
    Task UpdateAsync(long id, UpdateMaterialRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用。停止用而不是删除。</summary>
    Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken);
}
