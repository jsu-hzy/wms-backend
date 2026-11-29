using Microsoft.EntityFrameworkCore;
using Wms.Application.Inbound;
using Wms.Contracts.Common;
using Wms.Contracts.Inbound;
using Wms.Domain.Inbound;

namespace Wms.Infrastructure.Persistence.Inbound.Queries;

/// <summary>
/// 收货单查询实现。
///
/// 明细行的数量是 <c>Quantity</c> 值对象，不能在投影里直接取 <c>.Value</c>
/// （EF 无法翻译"属性里再取属性"），所以先物化聚合再在内存里转 DTO。
/// 收货单一次只查一单或一页（≤100），这点开销可以接受。
/// </summary>
internal sealed class ReceiptOrderQueries(InboundDbContext db) : IReceiptOrderQueries
{
    private readonly InboundDbContext _db = db;

    public async Task<ReceiptOrderDto?> GetAsync(long id, CancellationToken cancellationToken)
    {
        var order = await _db.ReceiptOrders
            .AsNoTracking()
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        return order is null ? null : Map(order);
    }

    public async Task<IReadOnlyList<ReceiptOrderDto>> ListAsync(
        byte? status,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.ReceiptOrders
            .AsNoTracking()
            .Include(x => x.Lines)
            .AsQueryable();

        if (status.HasValue)
        {
            var target = (ReceiptOrderStatus)status.Value;
            query = query.Where(x => x.Status == target);
        }

        var orders = await query
            .OrderByDescending(x => x.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        return orders.Select(Map).ToList();
    }

    public async Task<PagedResult<ReceiptOrderDto>> ListPagedAsync(
        byte? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = _db.ReceiptOrders
            .AsNoTracking()
            .Include(x => x.Lines)
            .AsQueryable();

        if (status.HasValue)
        {
            var target = (ReceiptOrderStatus)status.Value;
            query = query.Where(x => x.Status == target);
        }

        var total = await query.CountAsync(cancellationToken);

        var orders = await query
            .OrderByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<ReceiptOrderDto>(
            orders.Select(Map).ToList(), page, pageSize, total);
    }

    private static ReceiptOrderDto Map(ReceiptOrder order) => new(
        order.Id,
        order.ReceiptNo,
        order.WarehouseId,
        order.SupplierId,
        (byte)order.SourceType,
        (byte)order.Status,
        order.TotalExpectedQty.Value,
        order.ActualArrivalAt,
        order.Lines
            .OrderBy(line => line.LineNumber)
            .Select(line => new ReceiptOrderLineDto(
                line.LineNumber,
                line.MaterialId,
                line.UnitCode,
                line.ExpectedQuantity.Value,
                line.ReceivedQuantity.Value,
                line.RejectedQuantity.Value,
                line.BatchNo,
                line.ExpiryDate,
                (byte)line.Status))
            .ToList());
}
