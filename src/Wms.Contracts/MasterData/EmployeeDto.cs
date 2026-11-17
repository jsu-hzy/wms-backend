namespace Wms.Contracts.MasterData;

/// <summary>
/// 员工对外形状。<see cref="ZoneIds"/> 是该员工可作业的库区，
/// 直接决定 PDA 上能看到哪些任务 —— 前端按这个字段做数据权限。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="EmployeeNo">工号。</param>
/// <param name="EmployeeName">姓名。</param>
/// <param name="IsActive">是否在职。</param>
/// <param name="ZoneIds">绑定的库区 Id 列表。</param>
public sealed record EmployeeDto(
    long Id,
    string EmployeeNo,
    string EmployeeName,
    bool IsActive,
    IReadOnlyList<long> ZoneIds);
