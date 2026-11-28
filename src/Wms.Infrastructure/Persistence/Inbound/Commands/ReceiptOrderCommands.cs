using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.Inbound;
using Wms.Application.Inventory;
using Wms.Contracts.Inbound;
using Wms.Contracts.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.MasterData.Commands;
using Wms.Infrastructure.Persistence.Transactions;

namespace Wms.Infrastructure.Persistence.Inbound.Commands;

/// <summary>
/// 收货单写用例实现。
///
/// 这一层只做三件事：取聚合、调领域方法、保存。
/// 状态迁移与数量校验全部在 <see cref="ReceiptOrder"/> 里 ——
/// 检验标准：把这些命令类删掉换成别的实现，业务规则应该原样还在。
/// </summary>
internal sealed class ReceiptOrderCommands(
    InboundDbContext db,
    IInboundStockWriter stockWriter,
    ITransactionCoordinator transactions,
    IValidator<CreateReceiptOrderRequest> createValidator,
    IValidator<ReceiveLineRequest> receiveValidator,
    IValidator<SubmitInspectionRequest> inspectionValidator) : IReceiptOrderCommands
{
    private readonly InboundDbContext _db = db;
    private readonly IInboundStockWriter _stockWriter = stockWriter;

    public async Task<long> CreateAsync(CreateReceiptOrderRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createValidator, request, cancellationToken);

        var receiptNo = request.ReceiptNo.Trim();

        // 单号由 NumberingRule 原子生成，唯一索引是最后一道保险；
        // 这里提前查一次只是为了给出人能看懂的提示
        if (await _db.ReceiptOrders.AnyAsync(x => x.ReceiptNo == receiptNo, cancellationToken))
        {
            throw new DomainException($"收货单号 {receiptNo} 已存在。");
        }

        var order = ReceiptOrder.Create(
            receiptNo,
            request.WarehouseId,
            (ReceiptSourceType)request.SourceType,
            request.SupplierId,
            request.SourceNo,
            request.ExpectedArrivalDate,
            request.Remark);

        // 行号由聚合按顺序生成，不接受外部指定
        foreach (var line in request.Lines ?? [])
        {
            order.AddLine(line.MaterialId, line.UnitCode, Quantity.Of(line.ExpectedQuantity), line.Remark);
        }

        _db.ReceiptOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        return order.Id;
    }

    public async Task ReceiveLineAsync(long id, ReceiveLineRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(receiveValidator, request, cancellationToken);

        var order = await LoadAsync(id, cancellationToken);

        // 点收会同时推进单据状态，逻辑在聚合内部，避免"行收了单没变"的矛盾状态
        order.ReceiveLine(
            request.LineNumber,
            Quantity.Of(request.ReceivedQuantity),
            Quantity.Of(request.RejectedQuantity),
            request.BatchNo,
            request.ProductionDate,
            request.ExpiryDate);

        // 入库存的是「实收 - 当场拒收」：破损、短装这类现场就判定不能收的货，
        // 从来不该进库存。把它们记进库存再靠质检扣掉，"收到过多少"就永远算不清了。
        var stockableQuantity = request.ReceivedQuantity - request.RejectedQuantity;

        // 事务边界提到用例层：库存写入与单据状态必须同生共死。
        // 旧实现两个上下文各自提交，最坏情况是"库存有了、单据没存"，
        // 重试还会撞上"标签已存在"；现在由协调器统一提交，任一步失败整体回滚。
        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        if (stockableQuantity > 0m)
        {
            await _stockWriter.ReceiveInAsync(
                new ReceiveInRequest(
                    LabelCode: $"{order.ReceiptNo}-{request.LineNumber}",
                    MaterialId: order.GetLine(request.LineNumber).MaterialId,
                    UnitCode: order.GetLine(request.LineNumber).UnitCode,
                    Quantity: stockableQuantity,
                    WarehouseId: order.WarehouseId,
                    BatchNo: request.BatchNo,
                    ProductionDate: request.ProductionDate,
                    ExpiryDate: request.ExpiryDate,
                    SupplierId: order.SupplierId,
                    SourceType: (byte)order.SourceType,
                    SourceNo: order.ReceiptNo,
                    SourceLineNo: request.LineNumber),
                cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    public async Task StartInspectionAsync(long id, int lineNumber, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, cancellationToken);

        order.StartInspection(lineNumber);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SubmitInspectionAsync(long id, SubmitInspectionRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(inspectionValidator, request, cancellationToken);

        var order = await LoadAsync(id, cancellationToken);

        order.SubmitInspection(
            request.LineNumber,
            Quantity.Of(request.QualifiedQuantity),
            Quantity.Of(request.UnqualifiedQuantity));

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task PutawayLineAsync(long id, int lineNumber, long targetLocationId, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, cancellationToken);
        var line = order.GetLine(lineNumber);

        var taskNo = $"PA-{order.ReceiptNo}-{lineNumber}";

        // 上架数量 = 待检数量（实收 - 拒收）。
        // B3 会改成 line.PutawayQuantity（只上架合格量），但那必须与"质检回写库存"同批做；
        // 现在提前改，会让不合格的那部分永远留在暂存位，反而制造新的脏数据。
        var putawayQuantity = line.ReceivedQuantity.Value - line.RejectedQuantity.Value;

        if (putawayQuantity <= 0m)
        {
            throw new DomainException($"第 {lineNumber} 行没有可上架的货。");
        }

        // B3 之前只允许整行合格上架：部分合格行的合格量还没有从暂存位拆出来，
        // 这时按"实收 − 拒收"上架会把不合格品一起搬进正式货位。
        if (line.Status != ReceiptLineStatus.Qualified)
        {
            throw new DomainException(
                $"第 {lineNumber} 行当前为 {line.Status}，只有整行合格才能上架。");
        }

        // 校验与状态推进必须排在库存写入之前。
        // 旧实现先提交库存再校验：不合格行会把货移到正式货位之后才抛 422，
        // 重试时又因为"目标货位 == 当前货位"被拒，这一行就永久卡死。
        // 这里只在内存里推进状态，未提交；后续任何一步失败都会连状态一起回滚。
        order.MarkLinePutaway(lineNumber);

        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        // 幂等检查放进事务：并发穿透时由唯一索引兜底，而不是靠"先查一次"
        if (await _db.PutawayTasks.AnyAsync(x => x.TaskNo == taskNo, cancellationToken))
        {
            throw new DomainException($"第 {lineNumber} 行已有上架任务 {taskNo}，不能重复上架。");
        }

        var result = await _stockWriter.PutawayAsync(
            new PutawayStockRequest(
                LabelCode: $"{order.ReceiptNo}-{lineNumber}",
                Quantity: putawayQuantity,
                ToLocationId: targetLocationId,
                SourceNo: order.ReceiptNo,
                SourceLineNo: lineNumber),
            cancellationToken);

        var task = PutawayTask.Create(
            taskNo,
            order.Id,
            result.LabelId,
            line.MaterialId,
            Quantity.Of(putawayQuantity),
            result.FromLocationId);

        // 目标货位就是实际执行位置（推荐位置当前不参与，留字段给后续推荐算法）
        task.Complete(targetLocationId, operatorId: null, DateTime.Now);
        _db.PutawayTasks.Add(task);

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    public async Task CancelAsync(long id, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, cancellationToken);

        order.Cancel();
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// 取聚合时必须 Include 明细：行是聚合的一部分，
    /// 不带行就调 <c>ReceiveLine</c> 会找不到行；带错成 AsNoTracking 又改不动。
    /// </summary>
    private async Task<ReceiptOrder> LoadAsync(long id, CancellationToken cancellationToken) =>
        await _db.ReceiptOrders
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new DomainException($"收货单 {id} 不存在。");
}
