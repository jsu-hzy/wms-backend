using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData;

/// <summary>
/// 主数据读模型接口。
///
/// 为什么定义在 Application 而不是 Infrastructure？
/// 依赖方向：Api → Application ← Infrastructure。
/// Api 只认这里的接口，根本不知道底下是 EF Core 还是别的什么。
/// 将来报表换成 Dapper 手写 SQL，Api 一行都不用改。
///
/// 为什么只有查询、没有"返回实体"的方法？
/// 一旦允许上层拿到实体，就有人会在 Controller 里直接改属性再 SaveChanges，
/// 业务规则全部绕过。对外只给 DTO，写操作只能走 Application 的用例。
///
/// 为什么每个方法都带 CancellationToken？
/// 用户关页面、请求超时就该尽早取消，省下的是数据库连接和 IO。
/// 这是"默认把取消当正常路径"的写法，不是可选项。
/// </summary>
public interface IUnitQueries
{
    /// <summary>单位列表。主数据量小，不做分页。</summary>
    Task<IReadOnlyList<UnitDto>> ListAsync(bool? isActive, CancellationToken cancellationToken);
}

/// <summary>物料查询。</summary>
public interface IMaterialQueries
{
    /// <summary>
    /// 物料列表。<paramref name="keyword"/> 同时匹配编码和名称。
    /// </summary>
    /// <param name="keyword">模糊关键字，null 表示不过滤。</param>
    /// <param name="isActive">是否启用筛选，null 表示全部。</param>
    /// <param name="take">最多返回条数，防止一次拉全表。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IReadOnlyList<MaterialListItem>> ListAsync(
        string? keyword,
        bool? isActive,
        int take,
        CancellationToken cancellationToken);

    /// <summary>物料详情，找不到返回 null（而不是抛异常）。</summary>
    Task<MaterialDetail?> GetAsync(long id, CancellationToken cancellationToken);
}

/// <summary>仓库 / 库区 / 货位三级查询。</summary>
public interface IWarehouseQueries
{
    /// <summary>仓库列表。</summary>
    Task<IReadOnlyList<WarehouseDto>> ListAsync(bool? isActive, CancellationToken cancellationToken);

    /// <summary>库区列表，可按仓库过滤。</summary>
    Task<IReadOnlyList<ZoneDto>> ListZonesAsync(long? warehouseId, CancellationToken cancellationToken);

    /// <summary>货位列表，可按库区过滤。结果按拣货顺序排序。</summary>
    Task<IReadOnlyList<LocationDto>> ListLocationsAsync(long? zoneId, CancellationToken cancellationToken);
}

/// <summary>往来单位查询。</summary>
public interface IPartnerQueries
{
    /// <summary>按角色与启用状态筛选。</summary>
    Task<IReadOnlyList<PartnerDto>> ListAsync(
        byte? partnerType,
        bool? isActive,
        CancellationToken cancellationToken);
}

/// <summary>员工查询（含库区绑定，前端据此做 PDA 数据权限）。</summary>
public interface IEmployeeQueries
{
    /// <summary>员工列表。</summary>
    Task<IReadOnlyList<EmployeeDto>> ListAsync(bool? isActive, CancellationToken cancellationToken);
}
