namespace Wms.Application.MasterData;

/// <summary>
/// 当前员工可作业的库区集合。数据权限用，与功能权限（PermissionClaim）互补。
/// </summary>
public interface IEmployeeZoneAccess
{
    /// <summary>读取员工绑定的库区 Id；未绑定时返回空集合。</summary>
    Task<IReadOnlyList<long>> GetZoneIdsAsync(long employeeId, CancellationToken cancellationToken);
}
