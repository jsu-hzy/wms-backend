using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Queries;

/// <summary>
/// 员工查询的 EF 实现，包含库区绑定。
///
/// 为什么用 GroupJoin 一次查完，而不是"先查员工、再逐个查库区"？
/// 后者是典型的 N+1：20 个员工就是 21 条 SQL。
/// 这里一条 SQL 把绑定关系一起取回，在内存里分组装配。
/// </summary>
internal sealed class EmployeeQueries(MasterDataDbContext db) : IEmployeeQueries
{
    private readonly MasterDataDbContext _db = db;

    public async Task<IReadOnlyList<EmployeeDto>> ListAsync(bool? isActive, CancellationToken cancellationToken)
    {
        var employeeQuery = _db.Employees.AsNoTracking();

        if (isActive.HasValue)
        {
            employeeQuery = employeeQuery.Where(x => x.IsActive == isActive.Value);
        }

        // 左连接：没有绑定库区的员工也要出现在列表里（否则"查不到人"会被误判成数据丢了）
        var rows = await employeeQuery
            .GroupJoin(
                _db.EmployeeZones.AsNoTracking(),
                employee => employee.Id,
                binding => binding.EmployeeId,
                (employee, bindings) => new
                {
                    employee.Id,
                    employee.EmployeeNo,
                    employee.EmployeeName,
                    employee.IsActive,
                    ZoneIds = bindings.Select(b => b.ZoneId).ToList()
                })
            .OrderBy(x => x.EmployeeNo)
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new EmployeeDto(x.Id, x.EmployeeNo, x.EmployeeName, x.IsActive, x.ZoneIds))
            .ToList();
    }
}
