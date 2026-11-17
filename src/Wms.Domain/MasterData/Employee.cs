using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 员工。作业记录的"谁干的"就是指向这里。
///
/// 为什么不直接用登录账号（AppUser）当操作员？
/// 因为现场有"共用一台 PDA 的班组账号"这种真实情况，
/// 更普遍的情况是离职/换岗后账号会停用，但历史单据上的操作人必须还能显示。
/// 员工是人事实体，账号是登录实体，两者生命周期不同，不能合并。
/// </summary>
public sealed class Employee : AuditedEntity
{
    /// <summary>工号。数据库唯一。</summary>
    public string EmployeeNo { get; private set; } = string.Empty;

    /// <summary>姓名。</summary>
    public string EmployeeName { get; private set; } = string.Empty;

    /// <summary>是否在职。离职员工的历史记录仍要能查。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>导航属性：该员工可作业的库区绑定。</summary>
    public ICollection<EmployeeZone> ZoneBindings { get; private set; } = [];

    /// <summary>当前绑定的库区 Id（只读视图，给校验和 DTO 用）。</summary>
    public IReadOnlyCollection<long> ZoneIds => ZoneBindings.Select(x => x.ZoneId).ToList();

    /// <summary>
    /// 新建员工。工号不可改（单据上的操作人靠它定位到人）。
    /// </summary>
    public static Employee Create(string employeeNo, string employeeName)
    {
        EnsureText(employeeNo, "工号", 32);
        EnsureText(employeeName, "姓名", 50);

        return new Employee
        {
            EmployeeNo = employeeNo.Trim(),
            EmployeeName = employeeName.Trim(),
            IsActive = true
        };
    }

    /// <summary>修改姓名。</summary>
    public void Update(string employeeName)
    {
        EnsureText(employeeName, "姓名", 50);
        EmployeeName = employeeName.Trim();
    }

    /// <summary>停用（离职）。历史作业记录仍要能显示这个人。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>重新启用。</summary>
    public void Activate() => IsActive = true;

    /// <summary>
    /// 绑定库区。已绑定则什么都不做 —— 幂等。
    /// 为什么不做成"抛异常重复绑定"？绑定请求通常由界面整体提交，
    /// 里面天然包含已绑定的项，每次都报错会让前端很难用。
    /// </summary>
    public void BindZone(long zoneId)
    {
        if (zoneId <= 0)
        {
            throw new DomainException("库区 Id 必须大于 0。");
        }

        if (ZoneBindings.Any(x => x.ZoneId == zoneId))
        {
            return;
        }

        ZoneBindings.Add(EmployeeZone.Create(Id, zoneId));
    }

    /// <summary>解绑库区。未绑定则忽略。</summary>
    public void UnbindZone(long zoneId)
    {
        var binding = ZoneBindings.FirstOrDefault(x => x.ZoneId == zoneId);

        if (binding is not null)
        {
            ZoneBindings.Remove(binding);
        }
    }

    private static void EnsureText(string value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{fieldName}不能为空。");
        }

        if (value.Trim().Length > maxLength)
        {
            throw new DomainException($"{fieldName}不能超过 {maxLength} 个字符，当前 {value.Trim().Length}。");
        }
    }
}
