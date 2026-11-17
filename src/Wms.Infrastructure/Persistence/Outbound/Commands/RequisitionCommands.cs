using Microsoft.EntityFrameworkCore;
using Wms.Application.Outbound;
using Wms.Contracts.Outbound;
using Wms.Domain.Common;
using Wms.Domain.Outbound;

namespace Wms.Infrastructure.Persistence.Outbound.Commands;

/// <summary>
/// 要料单写用例实现。
///
/// 顺序很关键：先分配库存（库存域自己的事务），再回写要料单。
/// 反过来的话，如果分配失败，单据上已经写着"已分配"，而库存根本没锁上 ——
/// 这种不一致比直接失败更危险，因为它看起来很成功。
/// </summary>
internal sealed class RequisitionCommands(
    OutboundDbContext db,
    IOutboundStockWriter stockWriter) : IRequisitionCommands
{
    private readonly OutboundDbContext _db = db;
    private readonly IOutboundStockWriter _stockWriter = stockWriter;

    public async Task<long> CreateAsync(CreateRequisitionRequest request, CancellationToken cancellationToken)
    {
        var requisitionNo = request.RequisitionNo?.Trim();

        if (string.IsNullOrWhiteSpace(requisitionNo))
        {
            throw new DomainException("要料单号不能为空。");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            throw new DomainException("要料单至少要有一行明细。");
        }

        if (await _db.RequisitionOrders.AnyAsync(x => x.RequisitionNo == requisitionNo, cancellationToken))
        {
            throw new DomainException($"要料单号 {requisitionNo} 已存在。");
        }

        var order = RequisitionOrder.Create(
            requisitionNo,
            request.WarehouseId,
            request.RequesterDept,
            request.RequesterName,
            request.RequiredDate,
            (RequisitionPriority)request.Priority,
            request.Remark);

        foreach (var line in request.Lines)
        {
            order.AddLine(line.MaterialId, line.UnitCode, Quantity.Of(line.RequestedQuantity), line.Remark);
        }

        // 先分配库存、再落单据：
        // 反过来（先存单据再分配）会出现"单据已存在但分配失败"的僵尸单 ——
        // 用户看到 422 以为没建成，实际库里多了一张待分配的单。
        //
        // 批量分配把整张单的多行放进同一个库存事务：任一行分不到就全部回滚，
        // 不会留下"占了两行货、第三行没占"的半吊子状态。
        var allocateRequests = request.Lines
            .Select((line, index) => new AllocateRequest(
                line.MaterialId,
                order.WarehouseId,
                line.RequestedQuantity,
                order.RequisitionNo,
                index + 1))
            .ToList();

        var results = await _stockWriter.AllocateBatchAsync(allocateRequests, cancellationToken);

        // 批量分配按请求顺序返回，直接用下标回写 ——
        // 不要靠"物料+数量"去反查行号：同一张单里两行同物料同数量时必然错位。
        for (var i = 0; i < results.Count; i++)
        {
            order.RecordAllocation(i + 1, Quantity.Of(results[i].TotalAllocated));
        }

        order.MarkAllocated();

        _db.RequisitionOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        return order.Id;
    }

    public async Task ReleaseAsync(long id, CancellationToken cancellationToken)
    {
        var order = await _db.RequisitionOrders
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"要料单 {id} 不存在。");

        // 先释放库存（库存域事务），再回写单据：
        // 反过来会出现"单据说没占、库存还占着"，可用量长期偏小且没人发现。
        var released = await _stockWriter.ReleaseAsync(order.RequisitionNo, cancellationToken);

        if (released == 0)
        {
            throw new DomainException($"要料单 {order.RequisitionNo} 没有可释放的占用记录。");
        }

        order.ReleaseAllocations();
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<RequisitionDto?> GetAsync(long id, CancellationToken cancellationToken)
    {
        var order = await _db.RequisitionOrders
            .AsNoTracking()
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        return order is null
            ? null
            : new RequisitionDto(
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
                    .ToList());
    }
}
