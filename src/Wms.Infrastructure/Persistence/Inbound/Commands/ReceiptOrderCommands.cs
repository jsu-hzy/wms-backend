using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wms.Application.Common;
using Wms.Application.Inbound;
using Wms.Application.Inventory;
using Wms.Contracts.Inbound;
using Wms.Contracts.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inbound;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.Inventory;
using Wms.Infrastructure.Persistence.MasterData;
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
    MasterDataDbContext masterData,
    InventoryDbContext inventoryDb,
    ICurrentUserProvider currentUser,
    IInboundStockWriter stockWriter,
    ITransactionCoordinator transactions,
    INumberGenerator numbers,
    IIdempotencyStore idempotency,
    ILogger<ReceiptOrderCommands> logger,
    IValidator<CreateReceiptOrderRequest> createValidator,
    IValidator<ReceiveLineRequest> receiveValidator,
    IValidator<SubmitInspectionRequest> inspectionValidator) : IReceiptOrderCommands
{
    private readonly InboundDbContext _db = db;
    private readonly MasterDataDbContext _masterData = masterData;
    private readonly InventoryDbContext _inventory = inventoryDb;
    private readonly ICurrentUserProvider _currentUser = currentUser;
    private readonly IInboundStockWriter _stockWriter = stockWriter;
    private readonly INumberGenerator _numbers = numbers;
    private readonly IIdempotencyStore _idempotency = idempotency;
    private readonly ILogger<ReceiptOrderCommands> _logger = logger;

    public async Task<long> CreateAsync(CreateReceiptOrderRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createValidator, request, cancellationToken);

        var receiptNo = string.IsNullOrWhiteSpace(request.ReceiptNo)
            ? await _numbers.NextAsync("RECEIPT", cancellationToken)
            : request.ReceiptNo.Trim();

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
        var line = order.GetLine(request.LineNumber);
        var materialCode = await MaterialCodeAsync(line.MaterialId, cancellationToken);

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
                    MaterialId: line.MaterialId,
                    UnitCode: line.UnitCode,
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

        _logger.LogInformation(
            "收货点收 单号={OrderNo} 行={LineNo} 物料={MaterialCode} 数量={Qty} 从={FromLocation} 到={ToLocation} 操作人={OperatorId}",
            order.ReceiptNo,
            request.LineNumber,
            materialCode,
            request.ReceivedQuantity,
            "-",
            "-",
            _currentUser.UserName);
    }

    public async Task StartInspectionAsync(long id, int lineNumber, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, cancellationToken);

        order.StartInspection(lineNumber);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<InspectionResultDto> SubmitInspectionAsync(
        long id,
        SubmitInspectionRequest request,
        CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(inspectionValidator, request, cancellationToken);

        var order = await LoadAsync(id, cancellationToken);
        var line = order.GetLine(request.LineNumber);
        var materialCode = await MaterialCodeAsync(line.MaterialId, cancellationToken);

        // 同一行重复提交质检：直接返回第一次的结果，不重复回写库存也不重复开拒收单
        var cached = await _idempotency.TryGetAsync<InspectionResultDto>(
            "inbound.inspect.submit", order.ReceiptNo, request.LineNumber, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var qualified = Quantity.Of(request.QualifiedQuantity);
        var unqualified = Quantity.Of(request.UnqualifiedQuantity);

        // 待检量在领域方法执行前取：执行后行上的数量已变，再读就不是"检验了多少"
        var inspected = line.PendingInspectionQuantity;

        // 取号放在事务之外：号段允许跳号，但不该因为业务失败把号锁在事务里等回滚
        var inspectionNo = await _numbers.NextAsync("IQC", cancellationToken);

        // 先做领域校验（状态、合格+不合格=待检、数量关系），不合法连事务都不开
        order.SubmitInspection(request.LineNumber, qualified, unqualified);

        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        // 这一步是 R03 的修复核心：质检结果真的回写库存
        await _stockWriter.InspectAsync(
            new InspectStockRequest(
                LabelCode: $"{order.ReceiptNo}-{request.LineNumber}",
                QualifiedQuantity: qualified.Value,
                UnqualifiedQuantity: unqualified.Value,
                SourceNo: order.ReceiptNo,
                SourceLineNo: request.LineNumber),
            cancellationToken);

        var inspection = InspectionOrder.Create(
            inspectionNo,
            line.Id,
            line.MaterialId,
            inspected,
            remark: request.Remark);

        inspection.Complete(
            qualified,
            unqualified,
            inspectorId: null,
            inspectedAt: DateTime.Now,
            remark: request.Remark);

        _db.InspectionOrders.Add(inspection);

        string? rejectNo = null;

        // 不合格必须开单：只记在行上，三个月后就没人说得清这批货去哪了
        if (unqualified.Value > 0m)
        {
            rejectNo = await _numbers.NextAsync("REJECT", cancellationToken);

            var reason = string.IsNullOrWhiteSpace(request.RejectReason)
                ? "IQC 判定不合格"
                : request.RejectReason.Trim();

            _db.RejectOrders.Add(RejectOrder.Create(
                rejectNo,
                order.Id,
                line.Id,
                line.MaterialId,
                unqualified,
                line.UnitCode,
                reason,
                createdBy: _currentUser.UserName));
        }

        var result = new InspectionResultDto(
            inspectionNo,
            inspected.Value,
            qualified.Value,
            unqualified.Value,
            (byte)inspection.Result,
            rejectNo);

        _idempotency.Record(
            "inbound.inspect.submit", order.ReceiptNo, request.LineNumber, result);

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "质检提交 单号={OrderNo} 行={LineNo} 物料={MaterialCode} 数量={Qty} 从={FromLocation} 到={ToLocation} 操作人={OperatorId}",
            order.ReceiptNo,
            request.LineNumber,
            materialCode,
            $"合格{qualified.Value}/不合格{unqualified.Value}",
            "-",
            "-",
            _currentUser.UserName);

        return result;
    }

    public async Task FreezeRejectionAsync(long rejectOrderId, CancellationToken cancellationToken)
    {
        var reject = await _db.RejectOrders
            .FirstOrDefaultAsync(x => x.Id == rejectOrderId, cancellationToken)
            ?? throw new DomainException($"拒收单 {rejectOrderId} 不存在。");

        if (reject.IsHandled)
        {
            throw new DomainException($"拒收单 {reject.RejectNo} 当前为 {reject.Status}，已经处置过，不能再次转冻结。");
        }

        var line = await _db.ReceiptOrderLines
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == reject.ReceiptOrderLineId, cancellationToken)
            ?? throw new DomainException("拒收单对应的收货行不存在。");

        var order = await _db.ReceiptOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == reject.ReceiptOrderId, cancellationToken)
            ?? throw new DomainException($"收货单 {reject.ReceiptOrderId} 不存在。");

        reject.MarkFrozen(DateTime.Now);

        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        await _stockWriter.FreezeRejectionAsync(
            new ConcessionStockRequest(
                LabelCode: $"{order.ReceiptNo}-{line.LineNumber}",
                Quantity: reject.RejectQuantity.Value,
                SourceNo: reject.RejectNo,
                SourceLineNo: line.LineNumber),
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    public async Task<ConcessionResultDto> ApproveConcessionAsync(
        long receiptOrderId,
        long rejectOrderId,
        ConcessionRequest request,
        CancellationToken cancellationToken)
    {
        var reject = await _db.RejectOrders
            .FirstOrDefaultAsync(
                x => x.Id == rejectOrderId && x.ReceiptOrderId == receiptOrderId,
                cancellationToken)
            ?? throw new DomainException($"拒收单 {rejectOrderId} 不属于收货单 {receiptOrderId}。");

        if (reject.IsHandled)
        {
            throw new DomainException($"拒收单 {reject.RejectNo} 当前为 {reject.Status}，已经处置过，不能重复让步接收。");
        }

        var line = await _db.ReceiptOrderLines
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == reject.ReceiptOrderLineId, cancellationToken)
            ?? throw new DomainException("拒收单对应的收货行不存在。");

        var order = await _db.ReceiptOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == receiptOrderId, cancellationToken)
            ?? throw new DomainException($"收货单 {receiptOrderId} 不存在。");

        var inspection = await _db.InspectionOrders
            .Where(x => x.ReceiptOrderLineId == reject.ReceiptOrderLineId
                        && x.Result == InspectionResult.Unqualified)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new DomainException("该拒收单没有对应的不合格质检单，不能让步接收。");

        var approvedBy = _currentUser.UserName;

        // 领域方法先改内存状态：审批人和质检结论必须同批落库，不能只回库存不回单据。
        inspection.ApproveConcession(approvedBy, DateTime.Now, request.Remark);
        reject.MarkConcession(DateTime.Now);

        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

        await _stockWriter.ConcedeAsync(
            new ConcessionStockRequest(
                LabelCode: $"{order.ReceiptNo}-{line.LineNumber}",
                Quantity: reject.RejectQuantity.Value,
                SourceNo: reject.RejectNo,
                SourceLineNo: line.LineNumber),
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        return new ConcessionResultDto(
            reject.RejectNo,
            inspection.InspectionNo,
            approvedBy,
            reject.RejectQuantity.Value);
    }

    public async Task<IReadOnlyList<InspectionDto>> ListInspectionsAsync(
        long receiptOrderId,
        CancellationToken cancellationToken)
    {
        var lineIds = await _db.ReceiptOrderLines
            .Where(x => x.ReceiptOrderId == receiptOrderId)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        if (lineIds.Count == 0)
        {
            // 单号不存在与"没有质检记录"要分开：前者应该 404，不能静默返回空数组
            var exists = await _db.ReceiptOrders.AnyAsync(x => x.Id == receiptOrderId, cancellationToken);

            if (!exists)
            {
                throw new DomainException($"收货单 {receiptOrderId} 不存在。");
            }

            return [];
        }

        return await _db.InspectionOrders
            .AsNoTracking()
            .Where(x => lineIds.Contains(x.ReceiptOrderLineId))
            .OrderByDescending(x => x.Id)
            .Select(x => new InspectionDto(
                x.Id,
                x.InspectionNo,
                x.ReceiptOrderLineId,
                x.InspectedQuantity.Value,
                x.QualifiedQuantity.Value,
                x.UnqualifiedQuantity.Value,
                (byte)x.Result,
                x.InspectedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RejectOrderDto>> ListRejectionsAsync(
        byte? status,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.RejectOrders.AsNoTracking();

        if (status.HasValue)
        {
            query = query.Where(x => (byte)x.Status == status.Value);
        }

        return await query
            .OrderByDescending(x => x.Id)
            .Take(take)
            .Select(x => new RejectOrderDto(
                x.Id,
                x.RejectNo,
                x.ReceiptOrderId,
                x.ReceiptOrderLineId,
                x.MaterialId,
                x.UnitCode,
                x.RejectQuantity.Value,
                x.RejectReason,
                (byte)x.Status,
                x.HandledAt))
            .ToListAsync(cancellationToken);
    }

    public async Task HandleRejectionAsync(
        long rejectOrderId,
        HandleRejectRequest request,
        CancellationToken cancellationToken)
    {
        var reject = await _db.RejectOrders
            .FirstOrDefaultAsync(x => x.Id == rejectOrderId, cancellationToken)
            ?? throw new DomainException($"拒收单 {rejectOrderId} 不存在。");

        var now = DateTime.Now;

        // 库存已在质检时扣减，这里只收口处置状态：
        // 再做一次扣减就是重复扣减，账面会比实物少
        switch (request.Target)
        {
            case 2:
                reject.MarkReturned(now);
                break;
            case 3:
                reject.MarkScrapped(now);
                break;
            default:
                throw new DomainException("处置目标只能是 2（退回供应商）或 3（报废）。");
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<PutawayResultDto> PutawayLineAsync(long id, int lineNumber, long targetLocationId, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, cancellationToken);
        var line = order.GetLine(lineNumber);

        var cached = await _idempotency.TryGetAsync<PutawayResultDto>(
            "inbound.putaway", order.ReceiptNo, lineNumber, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var taskNo = $"PA-{order.ReceiptNo}-{lineNumber}";

        // 免检物料没有质检环节：收货即为可用，允许从「已收」直接上架。
        // 需检物料仍必须质检出结果 —— 否则不合格品会被一起搬进正式货位。
        var material = await _masterData.Materials
            .AsNoTracking()
            .Where(x => x.Id == line.MaterialId)
            .Select(x => new { x.IsInspectionExempt, x.MaterialCode })
            .FirstOrDefaultAsync(cancellationToken);

        var inspectionExempt = material?.IsInspectionExempt == true;
        var materialCode = material?.MaterialCode ?? "-";

        // 上架数量：需检行只上架**合格量**，免检行上架「实收 − 现场拒收」。
        // 取「实收 − 拒收」是 R04：部分合格 8/2 时会把 2 件不合格品一起搬进正式位。
        var putawayQuantity = inspectionExempt
            ? line.ReceivedQuantity.Value - line.RejectedQuantity.Value
            : line.PutawayQuantity.Value;

        if (putawayQuantity <= 0m)
        {
            throw new DomainException($"第 {lineNumber} 行没有可上架的合格品。");
        }

        if (!inspectionExempt
            && line.Status is not (ReceiptLineStatus.Qualified or ReceiptLineStatus.PartiallyQualified))
        {
            throw new DomainException(
                $"第 {lineNumber} 行当前为 {line.Status}，只有合格或部分合格才能上架。");
        }

        // 校验与状态推进必须排在库存写入之前。
        // 旧实现先提交库存再校验：不合格行会把货移到正式货位之后才抛 422，
        // 重试时又因为"目标货位 == 当前货位"被拒，这一行就永久卡死。
        // 这里只在内存里推进状态，未提交；后续任何一步失败都会连状态一起回滚。
        order.MarkLinePutaway(lineNumber, inspectionExempt);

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

        var recommendedLocationId = await RecommendLocationAsync(
            result.FromLocationId, line.MaterialId, putawayQuantity, cancellationToken);

        var task = PutawayTask.Create(
            taskNo,
            order.Id,
            result.LabelId,
            line.MaterialId,
            Quantity.Of(putawayQuantity),
            result.FromLocationId,
            recommendedLocationId);

        // 目标货位就是实际执行位置（推荐位置当前不参与，留字段给后续推荐算法）
        task.Complete(targetLocationId, operatorId: null, DateTime.Now);
        _db.PutawayTasks.Add(task);

        var putawayResult = new PutawayResultDto(
            taskNo, result.FromLocationId, targetLocationId, putawayQuantity);

        _idempotency.Record("inbound.putaway", order.ReceiptNo, lineNumber, putawayResult);

        await _db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "上架 单号={OrderNo} 行={LineNo} 物料={MaterialCode} 数量={Qty} 从={FromLocation} 到={ToLocation} 操作人={OperatorId}",
            order.ReceiptNo,
            lineNumber,
            materialCode,
            putawayQuantity,
            result.FromLocationId,
            targetLocationId,
            _currentUser.UserName);

        return putawayResult;
    }

    /// <summary>
    /// 生成上架任务时固化系统推荐货位。
    ///
    /// 规则与上架校验保持一致：同仓、启用、存储区/拣货区、容量够、专位不混放；
    /// 在此基础上优先推荐已经放过同物料的货位，减少后续找货路径。
    /// 没有合适的候选就返回 null —— 现场仍可由操作员指定，系统不强行塞一个错误建议。
    /// </summary>
    private async Task<long?> RecommendLocationAsync(
        long fromLocationId,
        long materialId,
        decimal quantity,
        CancellationToken cancellationToken)
    {
        var warehouseId = await (
            from location in _masterData.Locations.AsNoTracking()
            join zone in _masterData.Zones.AsNoTracking() on location.ZoneId equals zone.Id
            where location.Id == fromLocationId
            select (long?)zone.WarehouseId).FirstOrDefaultAsync(cancellationToken);

        if (warehouseId is null)
        {
            return null;
        }

        var candidates = await (
            from location in _masterData.Locations.AsNoTracking()
            join zone in _masterData.Zones.AsNoTracking() on location.ZoneId equals zone.Id
            where location.IsActive
               && zone.IsActive
               && zone.WarehouseId == warehouseId.Value
               && location.Id != fromLocationId
               && (zone.ZoneType == ZoneType.Storage || zone.ZoneType == ZoneType.Picking)
            select new
            {
                location.Id,
                location.IsMixAllowed,
                location.MaxCapacity,
                location.PickSequence
            }).ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            return null;
        }

        var candidateIds = candidates.Select(x => x.Id).ToList();
        var balances = await _inventory.Balances.AsNoTracking()
            .Where(x => candidateIds.Contains(x.LocationId))
            .Select(x => new { x.LocationId, x.MaterialId, x.OnHand })
            .ToListAsync(cancellationToken);

        return candidates
            .Select(candidate =>
            {
                var rows = balances.Where(x => x.LocationId == candidate.Id).ToList();
                var occupied = rows.Sum(x => x.OnHand.Value);
                var capacity = candidate.MaxCapacity.Value;
                var hasSameMaterial = rows.Any(x => x.MaterialId == materialId && x.OnHand.Value > 0m);
                var hasOtherMaterial = rows.Any(x => x.MaterialId != materialId && x.OnHand.Value > 0m);

                var eligible = (capacity <= 0m || occupied + quantity <= capacity)
                    && (candidate.IsMixAllowed || !hasOtherMaterial);

                return new { candidate, eligible, hasSameMaterial };
            })
            .Where(x => x.eligible)
            .OrderByDescending(x => x.hasSameMaterial)
            .ThenBy(x => x.candidate.PickSequence)
            .ThenBy(x => x.candidate.Id)
            .Select(x => (long?)x.candidate.Id)
            .FirstOrDefault();
    }

    public async Task CancelAsync(long id, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, cancellationToken);

        order.Cancel();
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>日志只记业务标识，物料编码查不到时用 "-"，不阻断业务。</summary>
    private async Task<string> MaterialCodeAsync(long materialId, CancellationToken cancellationToken) =>
        await _masterData.Materials
            .AsNoTracking()
            .Where(x => x.Id == materialId)
            .Select(x => x.MaterialCode)
            .FirstOrDefaultAsync(cancellationToken)
        ?? "-";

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
