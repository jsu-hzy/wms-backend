using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.Inbound;
using Wms.Application.Inventory;
using Wms.Contracts.Inbound;
using Wms.Contracts.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.MasterData.Commands;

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

        // 先让库存域记账，再保存单据：
        // 库存记账有自己的事务（标签 + 余额 + 流水三者原子）；
        // 如果反过来先存单据、记账失败，就会出现"单据说收了、库存里没有"的静默不一致。
        // 当前顺序下最坏情况是"库存有了、单据没存"，重试会命中"标签已存在"而显式报错，
        // 属于可见故障而不是数据污染。
        // TODO(M5)：两个上下文共用同一连接串，后续改成共享 DbTransaction，彻底消除这个窗口。
        // 入库存的是「实收 - 当场拒收」：破损、短装这类现场就判定不能收的货，
        // 从来不该进库存。把它们记进库存再靠质检扣掉，"收到过多少"就永远算不清了。
        var stockableQuantity = request.ReceivedQuantity - request.RejectedQuantity;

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

        // 幂等：同一行只能有一次上架任务。重复调用说明前端重复提交或操作员连点
        if (await _db.PutawayTasks.AnyAsync(x => x.TaskNo == taskNo, cancellationToken))
        {
            throw new DomainException($"第 {lineNumber} 行已有上架任务 {taskNo}，不能重复上架。");
        }

        // 上架数量 = 待检数量（实收 - 拒收）；不合格的数量不能上架
        var putawayQuantity = line.ReceivedQuantity.Value - line.RejectedQuantity.Value;

        // 先动库存（库存域自己的事务），再落任务与单据状态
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

        // 行状态推进到「已上架」；全部行终结时聚合会自动把单据置为已完成
        order.MarkLinePutaway(lineNumber);

        await _db.SaveChangesAsync(cancellationToken);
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
