namespace Wms.Contracts.MasterData;

/// <summary>新建员工请求。工号建好后不可改。</summary>
/// <param name="EmployeeNo">工号。</param>
/// <param name="EmployeeName">姓名。</param>
public sealed record CreateEmployeeRequest(
    string EmployeeNo,
    string EmployeeName);

/// <summary>修改员工请求。</summary>
/// <param name="EmployeeName">姓名。</param>
public sealed record UpdateEmployeeRequest(string EmployeeName);

/// <summary>
/// 设置员工可作业库区（整体替换，不是增量追加）。
/// 用整体替换而不是 add/remove 两个接口：界面就是"勾选保存"，
/// 两次请求做一件事会引入中间态，网络中断时留下半套绑定。
/// </summary>
/// <param name="ZoneIds">库区 Id 列表。</param>
public sealed record SetEmployeeZonesRequest(IReadOnlyList<long> ZoneIds);
