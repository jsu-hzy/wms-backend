using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;
using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Commands;

/// <summary>
/// 员工写用例实现。
///
/// 库区绑定是"整体替换"语义：先算差集，再删旧增新。
/// 为什么不"全删再全插"？因为那样每次保存都会重建绑定行，
/// CreatedAt（谁在什么时候给我加了权限）这个审计信息就永远丢了 ——
/// 而权限变更是最需要追溯的操作之一。
/// </summary>
internal sealed class EmployeeCommands(
    MasterDataDbContext db,
    IValidator<CreateEmployeeRequest> createValidator,
    IValidator<UpdateEmployeeRequest> updateValidator,
    IValidator<SetEmployeeZonesRequest> setZonesValidator) : IEmployeeCommands
{
    private readonly MasterDataDbContext _db = db;

    public async Task<long> CreateAsync(CreateEmployeeRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createValidator, request, cancellationToken);

        var employeeNo = request.EmployeeNo.Trim();

        if (await _db.Employees.AnyAsync(x => x.EmployeeNo == employeeNo, cancellationToken))
        {
            throw new DomainException($"工号 {employeeNo} 已存在。");
        }

        var employee = Employee.Create(employeeNo, request.EmployeeName);
        _db.Employees.Add(employee);

        await _db.SaveChangesAsync(cancellationToken);
        return employee.Id;
    }

    public async Task UpdateAsync(long id, UpdateEmployeeRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(updateValidator, request, cancellationToken);

        var employee = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"员工 {id} 不存在。");

        employee.Update(request.EmployeeName);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken)
    {
        var employee = await _db.Employees.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"员工 {id} 不存在。");

        if (isActive)
        {
            employee.Activate();
        }
        else
        {
            employee.Deactivate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetZonesAsync(long id, SetEmployeeZonesRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(setZonesValidator, request, cancellationToken);

        var employee = await _db.Employees
            .Include(x => x.ZoneBindings)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"员工 {id} 不存在。");

        var targetZoneIds = request.ZoneIds.Distinct().ToList();

        // 库区必须存在且启用：给员工绑定一个已停用的库区，
        // 等于发了一张永远刷不出任务的门禁卡
        if (targetZoneIds.Count > 0)
        {
            var validZoneIds = await _db.Zones
                .Where(x => targetZoneIds.Contains(x.Id) && x.IsActive)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            var missing = targetZoneIds.Except(validZoneIds).ToList();
            if (missing.Count > 0)
            {
                throw new DomainException(
                    $"库区 {string.Join(", ", missing)} 不存在或已停用，不能绑定给员工。");
            }
        }

        // 先记下要删的绑定实体，再改集合：直接改集合会丢失对要删除对象的引用
        var toRemove = employee.ZoneBindings
            .Where(binding => !targetZoneIds.Contains(binding.ZoneId))
            .ToList();

        _db.EmployeeZones.RemoveRange(toRemove);

        foreach (var zoneId in targetZoneIds)
        {
            employee.BindZone(zoneId);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
