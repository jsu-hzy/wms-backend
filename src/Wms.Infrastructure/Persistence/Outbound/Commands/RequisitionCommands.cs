using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wms.Application.Common;
using Wms.Application.Outbound;
using Wms.Contracts.Outbound;
using Wms.Domain.Common;
using Wms.Domain.Outbound;
using Wms.Infrastructure.Persistence.Transactions;

namespace Wms.Infrastructure.Persistence.Outbound.Commands;

/// <summary>
/// 要料单写用例实现。
///
/// 释放与发货这两个动作，都是"库存变动 + 单据状态"两件事，
/// 现在各自包在一个事务里：失败时两者一起回滚，
/// 不会再出现"库存放了、单据还说占着"或"货进在途、单据还等待发"。
/// </summary>
internal sealed class RequisitionCommands(
    OutboundDbContext db,
    IOutboundStockWriter stockWriter,
    ITransactionCoordinator transactions,
    INumberGenerator numbers,
    ICurrentUserProvider currentUser,
    ILogger<RequisitionCommands> logger) : IRequisitionCommands
{
    private readonly OutboundDbContext _db = db;
    private readonly IOutboundStockWriter _stockWriter = stockWriter;
    private readonly INumberGenerator _numbers = numbers;
    private readonly ICurrentUserProvider _currentUser = currentUser;
    private readonly ILogger<RequisitionCommands> _logger = logger;

    public async Task<long> CreateAsync(CreateRequisitionRequest request, CancellationToken cancellationToken)
    {
        var requisitionNo = string.IsNullOrWhiteSpace(request.RequisitionNo)
            ? await _numbers.NextAsync("REQ", cancellationToken)
            : request.RequisitionNo.Trim();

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

        // 建单 + 分配 + 生成任务三者包在一个事务里：
        // 以前是"先分配库存、再保存单据、失败了补偿释放"，进程在补偿前崩掉就会留下孤儿占用。
        // 现在任一环节失败都整体回滚，不留补偿窗口。
        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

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

        // 按「行 × 库区」拆拣货任务：
        // 一条要料行可能从两个库区的货位各占一部分，而任务单是派给"某个库区的人"的。
        // 不拆的话，一张任务单会同时出现在两个库区的任务列表里，两边都以为自己该拣全部。
        var taskCount = 0;

        for (var i = 0; i < results.Count; i++)
        {
            var line = order.GetLine(i + 1);
            var byZone = results[i].Allocations.GroupBy(allocation => allocation.ZoneId);
            var zoneSeq = 0;

            foreach (var group in byZone)
            {
                zoneSeq++;
                var zoneQuantity = group.Sum(allocation => allocation.Quantity);

                _db.PickTasks.Add(PickTask.Create(
                    // 任务号带单据 Id + 行号 + 分区序号：既唯一又可读，排查时一眼能定位
                    taskNo: $"PK{order.Id:D6}{i + 1:D2}{zoneSeq:D2}",
                    requisitionNo: order.RequisitionNo,
                    warehouseId: order.WarehouseId,
                    zoneId: group.Key,
                    materialId: line.MaterialId,
                    unitCode: line.UnitCode,
                    requiredQuantity: Quantity.Of(zoneQuantity),
                    allocatedQuantity: Quantity.Of(zoneQuantity),
                    requisitionOrderLineId: line.Id,
                    // 行号是库存占用的来源标识，拣货扣减要靠它精确定位（R01）
                    requisitionOrderLineNo: line.LineNumber));

                taskCount++;
            }
        }

        if (taskCount > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);

        return order.Id;
    }

    public async Task ReleaseAsync(long id, CancellationToken cancellationToken)
    {
        var order = await _db.RequisitionOrders
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"要料单 {id} 不存在。");

        // 先做领域校验（状态、行是否已拣），**通过后**再动库存。
        // 反过来（旧实现）：库存已经释放、单据却因为状态不符抛 422 ——
        // 单据还显示"已分配"，占用量却没了，可用量凭空变多（R08 的第二半）。
        // 这里只在内存里改单据，save 放在库存释放成功之后，失败则整体不落库。
        order.ReleaseAllocations();

        // 释放库存与单据回退同一事务：任一步失败整体回滚
        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        var released = await _stockWriter.ReleaseAsync(order.RequisitionNo, cancellationToken);

        if (released == 0)
        {
            throw new DomainException($"要料单 {order.RequisitionNo} 没有可释放的占用记录。");
        }

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    public async Task ShipAsync(long id, CancellationToken cancellationToken)
    {
        var order = await _db.RequisitionOrders
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"要料单 {id} 不存在。");

        // 先校验并推进状态（内存中），再动库存：
        // 旧实现先发货、后校验，状态不符时抛错但货已经进在途仓了（R07）
        order.MarkShipped();

        // 库存搬迁与状态推进同一事务：失败时货不会半路停在在途仓
        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        await _stockWriter.ShipToTransitAsync(order.RequisitionNo, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "发货转在途 单号={OrderNo} 行={LineNo} 物料={MaterialCode} 数量={Qty} 从={FromLocation} 到={ToLocation} 操作人={OperatorId}",
            order.RequisitionNo,
            "-",
            "-",
            order.TotalRequestedQuantity.Value,
            $"仓库{order.WarehouseId}",
            "在途仓",
            _currentUser.UserName);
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
