namespace Wms.Contracts.MasterData;

/// <summary>新建仓库请求。</summary>
/// <param name="WarehouseCode">编码。</param>
/// <param name="WarehouseName">名称。</param>
/// <param name="IsVirtual">是否在途虚拟仓（建好后不可改）。</param>
public sealed record CreateWarehouseRequest(
    string WarehouseCode,
    string WarehouseName,
    bool IsVirtual);

/// <summary>修改仓库请求（只能改名称）。</summary>
/// <param name="WarehouseName">名称。</param>
public sealed record UpdateWarehouseRequest(string WarehouseName);

/// <summary>新建库区请求。</summary>
/// <param name="ZoneCode">编码。</param>
/// <param name="ZoneName">名称。</param>
/// <param name="WarehouseId">所属仓库。</param>
/// <param name="ZoneType">1 收货 / 2 存储 / 3 拣货 / 4 发货 / 5 不良品 / 6 在途。</param>
public sealed record CreateZoneRequest(
    string ZoneCode,
    string ZoneName,
    long WarehouseId,
    byte ZoneType);

/// <summary>修改库区请求（所属仓库不可改）。</summary>
/// <param name="ZoneName">名称。</param>
/// <param name="ZoneType">库区类型。</param>
public sealed record UpdateZoneRequest(
    string ZoneName,
    byte ZoneType);

/// <summary>新建货位请求。</summary>
/// <param name="LocationCode">货位编码。</param>
/// <param name="ZoneId">所属库区。</param>
/// <param name="MaxCapacity">容量上限，0 表示不限。</param>
/// <param name="IsMixAllowed">是否允许混放。</param>
/// <param name="PickSequence">拣货顺序。</param>
/// <param name="AisleCode">巷道。</param>
/// <param name="RackNo">货架。</param>
/// <param name="LevelNo">层。</param>
/// <param name="PositionNo">位。</param>
public sealed record CreateLocationRequest(
    string LocationCode,
    long ZoneId,
    decimal MaxCapacity,
    bool IsMixAllowed = true,
    int PickSequence = 0,
    string? AisleCode = null,
    string? RackNo = null,
    byte? LevelNo = null,
    string? PositionNo = null);

/// <summary>修改货位请求（编码与所属库区不可改）。</summary>
/// <param name="MaxCapacity">容量上限。</param>
/// <param name="IsMixAllowed">是否允许混放。</param>
/// <param name="PickSequence">拣货顺序。</param>
public sealed record UpdateLocationRequest(
    decimal MaxCapacity,
    bool IsMixAllowed,
    int PickSequence);
