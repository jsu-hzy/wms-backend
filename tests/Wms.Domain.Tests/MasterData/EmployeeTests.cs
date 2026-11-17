using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Domain.Tests.MasterData;

/// <summary>
/// 员工与库区绑定的规则测试。
///
/// 绑定是 PDA 数据权限的来源，所以重点测两件事：
/// 重复绑定要幂等（界面整体提交时天然会带已绑定的项），
/// 解绑不存在的库区不能抛错（用户可能刚被别人解绑过）。
/// </summary>
public sealed class EmployeeTests
{
    [Fact]
    public void 新建员工默认在职且没有库区权限()
    {
        var employee = Employee.Create("E100", "测试员工");

        Assert.True(employee.IsActive);
        Assert.Empty(employee.ZoneIds);
    }

    [Fact]
    public void 工号为空应被拒绝()
    {
        Assert.Throws<DomainException>(() => Employee.Create("  ", "测试员工"));
    }

    [Fact]
    public void 绑定库区后应出现在权限列表里()
    {
        var employee = Employee.Create("E101", "测试员工");

        employee.BindZone(2);
        employee.BindZone(3);

        Assert.Equal(2, employee.ZoneIds.Count);
        Assert.Contains(2L, employee.ZoneIds);
        Assert.Contains(3L, employee.ZoneIds);
    }

    [Fact]
    public void 重复绑定同一库区应幂等()
    {
        var employee = Employee.Create("E102", "测试员工");

        employee.BindZone(2);
        employee.BindZone(2);

        Assert.Single(employee.ZoneIds);
    }

    [Fact]
    public void 解绑不存在的库区不应抛错()
    {
        var employee = Employee.Create("E103", "测试员工");

        employee.UnbindZone(99);

        Assert.Empty(employee.ZoneIds);
    }

    [Fact]
    public void 绑定非法库区Id应被拒绝()
    {
        var employee = Employee.Create("E104", "测试员工");

        Assert.Throws<DomainException>(() => employee.BindZone(0));
    }
}
