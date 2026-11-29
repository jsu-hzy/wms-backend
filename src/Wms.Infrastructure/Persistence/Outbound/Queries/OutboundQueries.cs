using Microsoft.EntityFrameworkCore;
using Wms.Application.Outbound;
using Wms.Contracts.Common;
using Wms.Contracts.Outbound;
using Wms.Domain.Outbound;

namespace Wms.Infrastructure.Persistence.Outbound.Queries;

/// <summary>
/// 出库读模型实现。
///
/// 两个列表都用 AsNoTracking + 只投影需要的列：
/// 拣货任务在 PDA 上会被高频轮询，把实体整套拉进内存是浪费。
/// 注意数量是 <c>Quantity</c> 值对象，投影里不能取 <c>.Value</c>（无法翻译），
/// 所以先物化再在内存里转换。
/// </summary>
internal sealed class OutboundQueries(OutboundDbContext db) : IOutboundQueries
{
    private readonly OutboundDbContext _db = db;

    public async Task<IReadOnlyList<RequisitionDto>> ListRequisitionsAsync(
        byte? status,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.RequisitionOrders
            .AsNoTracking()
            .Include(x => x.Lines)
            .AsQueryable();

        if (status.HasValue)
        {
            var target = (RequisitionOrderStatus)status.Value;
            query = query.Where(x => x.Status == target);
        }

        var orders = await query
            .OrderByDescending(x => x.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        return orders
            .Select(order => new RequisitionDto(
                order.Id,
                order.RequisitionNo,
                order.WarehouseId,
                (byte)order.Status,
                (byte)order.Priority,
                order.TotalRequestedQuantity.Value,
                order.Lines
                    .OrderBy(line => line.LineNumber)
                    .Select(line => new RequisitionLineDto(
                        line.LineNumber,
                        line.MaterialId,
                        line.UnitCode,
                        line.RequestedQuantity.Value,
                        line.AllocatedQuantity.Value,
                        (byte)line.Status))
                    .ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<PickTaskDto>> ListPickTasksAsync(
        byte? status,
        long? zoneId,
        IReadOnlyCollection<long> allowedZoneIds,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.PickTasks.AsNoTracking()
            .Where(task => allowedZoneIds.Contains(task.ZoneId));

        if (status.HasValue)
        {
            var target = (PickTaskStatus)status.Value;
            query = query.Where(x => x.Status == target);
        }

        if (zoneId.HasValue)
        {
            query = query.Where(x => x.ZoneId == zoneId.Value);
        }

        var tasks = await query
            .OrderBy(x => x.Status)
            .ThenByDescending(x => x.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        return tasks
            .Select(task => new PickTaskDto(
                task.Id,
                task.TaskNo,
                task.RequisitionNo,
                task.ZoneId,
                task.MaterialId,
                task.UnitCode,
                task.RequiredQuantity.Value,
                task.AllocatedQuantity.Value,
                task.PickedQuantity.Value,
                (byte)task.Status,
                task.OperatorId))
            .ToList();
    }

    public async Task<PagedResult<PickTaskDto>> ListPickTasksPagedAsync(
        byte? status,
        long? zoneId,
        IReadOnlyCollection<long> allowedZoneIds,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = _db.PickTasks.AsNoTracking()
            .Where(task => allowedZoneIds.Contains(task.ZoneId));

        if (status.HasValue)
        {
            var target = (PickTaskStatus)status.Value;
            query = query.Where(x => x.Status == target);
        }

        if (zoneId.HasValue)
        {
            query = query.Where(x => x.ZoneId == zoneId.Value);
        }

        var total = await query.CountAsync(cancellationToken);

        var tasks = await query
            .OrderByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = tasks
            .Select(task => new PickTaskDto(
                task.Id,
                task.TaskNo,
                task.RequisitionNo,
                task.ZoneId,
                task.MaterialId,
                task.UnitCode,
                task.RequiredQuantity.Value,
                task.AllocatedQuantity.Value,
                task.PickedQuantity.Value,
                (byte)task.Status,
                task.OperatorId))
            .ToList();

        return new PagedResult<PickTaskDto>(items, page, pageSize, total);
    }

    public async Task<long?> GetPickTaskZoneIdAsync(
        long taskId,
        CancellationToken cancellationToken) =>
        await _db.PickTasks
            .AsNoTracking()
            .Where(task => task.Id == taskId)
            .Select(task => (long?)task.ZoneId)
            .FirstOrDefaultAsync(cancellationToken);
}
