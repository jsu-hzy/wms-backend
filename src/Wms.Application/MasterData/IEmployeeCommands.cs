using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData;

/// <summary>
/// 员工写用例。库区绑定直接决定 PDA 数据权限，所以单独一个方法、
/// 且做整体替换语义（见 <see cref="SetEmployeeZonesRequest"/>）。
/// </summary>
public interface IEmployeeCommands
{
    /// <summary>新建员工，返回 Id。</summary>
    Task<long> CreateAsync(CreateEmployeeRequest request, CancellationToken cancellationToken);

    /// <summary>修改姓名。</summary>
    Task UpdateAsync(long id, UpdateEmployeeRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用。</summary>
    Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken);

    /// <summary>整体替换员工的库区绑定。库区不存在时拒绝整单。</summary>
    Task SetZonesAsync(long id, SetEmployeeZonesRequest request, CancellationToken cancellationToken);
}
