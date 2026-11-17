using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData;

/// <summary>
/// 库房组织结构的写用例：仓库 → 库区 → 货位 三级。
///
/// 为什么三级放在同一个接口里？
/// 它们是一个整体：新建库区必须指定仓库、新建货位必须指定库区，
/// 校验"父级是否存在""父级是否停用"需要跨级查询。
/// 拆成三个接口后，每个实现都要重复查父级，反而更难维护。
/// 注意这与"库存三个 Writer 不许合并"不矛盾 ——
/// 那边合并会变成上帝接口（三种完全不同的业务），这边本来就是一棵树。
/// </summary>
public interface IOrganizationCommands
{
    /// <summary>新建仓库，返回 Id。</summary>
    Task<long> CreateWarehouseAsync(CreateWarehouseRequest request, CancellationToken cancellationToken);

    /// <summary>修改仓库名称。</summary>
    Task UpdateWarehouseAsync(long id, UpdateWarehouseRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用仓库。仓库下还有启用的库区时不许停用。</summary>
    Task SetWarehouseActiveAsync(long id, bool isActive, CancellationToken cancellationToken);

    /// <summary>新建库区，返回 Id。</summary>
    Task<long> CreateZoneAsync(CreateZoneRequest request, CancellationToken cancellationToken);

    /// <summary>修改库区名称与类型。</summary>
    Task UpdateZoneAsync(long id, UpdateZoneRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用库区。</summary>
    Task SetZoneActiveAsync(long id, bool isActive, CancellationToken cancellationToken);

    /// <summary>新建货位，返回 Id。</summary>
    Task<long> CreateLocationAsync(CreateLocationRequest request, CancellationToken cancellationToken);

    /// <summary>修改货位容量/混放/拣货顺序。</summary>
    Task UpdateLocationAsync(long id, UpdateLocationRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用货位。</summary>
    Task SetLocationActiveAsync(long id, bool isActive, CancellationToken cancellationToken);
}
