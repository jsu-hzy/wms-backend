namespace Wms.Contracts.MasterData;

/// <summary>
/// 仓库对外形状。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="WarehouseCode">仓库编码。</param>
/// <param name="WarehouseName">仓库名称。</param>
/// <param name="IsVirtual">是否在途虚拟仓。报表统计要排除它。</param>
/// <param name="IsActive">是否启用。</param>
public sealed record WarehouseDto(
    long Id,
    string WarehouseCode,
    string WarehouseName,
    bool IsVirtual,
    bool IsActive);

/// <summary>
/// 库区对外形状。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="ZoneCode">库区编码。</param>
/// <param name="ZoneName">库区名称。</param>
/// <param name="WarehouseId">所属仓库。</param>
/// <param name="ZoneType">库区类型（1 收货 2 存储 3 拣货 4 发货 5 不良品 6 在途）。</param>
/// <param name="IsActive">是否启用。</param>
public sealed record ZoneDto(
    long Id,
    string ZoneCode,
    string ZoneName,
    long WarehouseId,
    byte ZoneType,
    bool IsActive);

/// <summary>
/// 货位对外形状。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="LocationCode">货位编码。</param>
/// <param name="ZoneId">所属库区。</param>
/// <param name="MaxCapacity">容量上限（0 表示不限）。</param>
/// <param name="IsMixAllowed">是否允许混放。</param>
/// <param name="PickSequence">拣货顺序，小的先拣。</param>
/// <param name="IsActive">是否启用。</param>
public sealed record LocationDto(
    long Id,
    string LocationCode,
    long ZoneId,
    decimal MaxCapacity,
    bool IsMixAllowed,
    int PickSequence,
    bool IsActive);
