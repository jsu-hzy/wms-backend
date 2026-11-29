using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Contracts.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.MasterData;
using Wms.Infrastructure.Persistence.Transactions;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 收货入库的库存记账实现 —— **唯一**会因收货而修改库存表的地方。
///
/// 它同时用到两个 DbContext：
/// <list type="bullet">
/// <item>库存上下文：写标签、余额、流水；</item>
/// <item>主数据上下文（只读）：解析收货暂存位、判断物料是否免检。</item>
/// </list>
/// 跨域只允许"读别人的主数据 + 写自己的表"，不允许直接 UPDATE 别人的表。
///
/// 为什么收货要记到"收货暂存位"而不是直接进正式货位？
/// 货到现场只是卸在收货区，还没决定放哪。直接记到正式货位等于系统替仓管做了上架决策，
/// 之后盘点就会发现"系统说在 A 区、实际货还在收货区"。
///
/// 为什么要显式开事务、分两次 SaveChanges？
/// 标签先落库才能拿到自增 Id，余额与流水都要引用它 ——
/// 中间任何一步失败都必须整体回滚，否则会留下"有标签没库存"的孤儿数据。
/// </summary>
internal sealed class InboundStockWriter(
    InventoryDbContext inventoryDb,
    MasterDataDbContext masterDataDb,
    ITransactionCoordinator transactions) : IInboundStockWriter
{
    /// <summary>流水来源类型：1 = 收货单。</summary>
    private const byte SourceTypeReceipt = 1;

    public async Task<ReceiveInResult> ReceiveInAsync(ReceiveInRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("收货入库数量必须大于 0。");
        }

        var labelCode = request.LabelCode?.Trim();

        if (string.IsNullOrWhiteSpace(labelCode))
        {
            throw new DomainException("收货入库必须生成标签码。");
        }

        // 重复标签一律拒绝：同一个 (单号, 行号) 只应该入库一次。
        // 主保护是单据状态（已收货的行不能再点收），这里是第二道保险。
        var labelExists = await inventoryDb.Labels
            .AnyAsync(x => x.LabelCode == labelCode, cancellationToken);

        if (labelExists)
        {
            throw new DomainException($"标签 {labelCode} 已存在，不能重复入库。");
        }

        var slot = await ResolveReceivingLocationAsync(request.WarehouseId, cancellationToken);
        var material = await masterDataDb.Materials
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.MaterialId, cancellationToken)
            ?? throw new DomainException($"物料 {request.MaterialId} 不存在，无法入库。");

        // 免检物料直接进可用库存；需要检的先进待检，等 IQC 放行
        var status = material.IsInspectionExempt ? InventoryStatus.Available : InventoryStatus.Inspection;
        var quantity = Quantity.Of(request.Quantity);

        // 有环境事务时加入它，提交权交给调用方：
        // 这样"库存已提交、单据保存失败"的窗口被彻底消掉
        if (transactions.HasActiveTransaction)
        {
            await transactions.EnlistAsync(inventoryDb, cancellationToken);

            var enrolled = await InsertStockAsync(request, labelCode, slot, status, quantity, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);

            return enrolled;
        }

        // 没有环境事务时保持原有行为：自己开、自己提交。
        // 后台任务、单域调用、测试仍然可以直接用，不必先造一个外层事务。
        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transactionScope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

            var result = await InsertStockAsync(request, labelCode, slot, status, quantity, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            await transactionScope.CommitAsync(cancellationToken);

            return result;
        });
    }

    /// <summary>
    /// 收货入库的核心写入：标签 → 余额 → 流水。
    ///
    /// 不含事务控制：由调用方的环境事务、或外层自建事务决定边界。
    /// 中间那次 SaveChanges 是必要的（余额与流水要引用标签自增 Id），
    /// 但它只是把语句发给当前事务，并未提交，失败仍可整体回滚。
    /// </summary>
    private async Task<ReceiveInResult> InsertStockAsync(
        ReceiveInRequest request,
        string labelCode,
        ReceivingSlot slot,
        InventoryStatus status,
        Quantity quantity,
        CancellationToken cancellationToken)
    {
        var label = Label.Create(
            labelCode,
            request.MaterialId,
            request.UnitCode,
            quantity,
            MapSourceType(request.SourceType),
            request.BatchNo,
            request.ProductionDate,
            request.ExpiryDate,
            request.SupplierId,
            request.SourceNo);

        inventoryDb.Labels.Add(label);

        // 先保存拿标签自增 Id：余额与流水都要引用它
        await inventoryDb.SaveChangesAsync(cancellationToken);

        // 同一标签 + 货位 + 状态只能有一条余额（数据库有唯一约束兜底）。
        // 这里是新标签，理论上不会有存量余额，但仍按"查不到就建"处理，
        // 这样将来支持"同一标签分次入库"时逻辑不用改。
        var balance = await inventoryDb.Balances
            .FirstOrDefaultAsync(
                x => x.LabelId == label.Id && x.LocationId == slot.LocationId && x.Status == status,
                cancellationToken);

        if (balance is null)
        {
            balance = InventoryBalance.Create(
                labelId: label.Id,
                materialId: request.MaterialId,
                warehouseId: slot.WarehouseId,
                zoneId: slot.ZoneId,
                locationId: slot.LocationId,
                batchNo: request.BatchNo,
                status: status,
                expiryDate: request.ExpiryDate);

            inventoryDb.Balances.Add(balance);
        }

        var beforeOnHand = balance.OnHand.Value;
        balance.Increase(quantity);

        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: request.MaterialId,
            warehouseId: slot.WarehouseId,
            zoneId: slot.ZoneId,
            locationId: slot.LocationId,
            moveType: StockMoveType.ReceiveIn,
            quantityDelta: request.Quantity,
            beforeOnHand: beforeOnHand,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: balance.Id == 0 ? null : balance.Id,
            batchNo: request.BatchNo,
            sourceLineNo: request.SourceLineNo));

        return new ReceiveInResult(label.Id, balance.Id, balance.OnHand.Value, (byte)status);
    }

    public async Task<PutawayStockResult> PutawayAsync(PutawayStockRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("上架数量必须大于 0。");
        }

        var labelCode = request.LabelCode?.Trim()
            ?? throw new DomainException("上架必须指定标签码。");

        var label = await inventoryDb.Labels
            .FirstOrDefaultAsync(x => x.LabelCode == labelCode, cancellationToken)
            ?? throw new DomainException($"标签 {labelCode} 不存在，无法上架。");

        var target = await ResolveLocationAsync(request.ToLocationId, cancellationToken);

        if (transactions.HasActiveTransaction)
        {
            await transactions.EnlistAsync(inventoryDb, cancellationToken);

            var enrolled = await MoveToStorageAsync(request, label, target, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);

            return enrolled;
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

            var result = await MoveToStorageAsync(request, label, target, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return result;
        });
    }

    /// <summary>
    /// 上架的核心写入：源余额扣减 → 目标余额增加 → 两条流水。
    /// 同样不含事务控制，由外层决定边界。
    /// </summary>
    private async Task<PutawayStockResult> MoveToStorageAsync(
        PutawayStockRequest request,
        Label label,
        ReceivingSlot target,
        CancellationToken cancellationToken)
    {
            // 目标货位校验必须在任何库存变动之前：
            // 先移库再校验，失败时货已经在正式位、单据却没推进，重试还会撞
            // "目标货位 == 当前货位"，这一行就永久卡死（R02）
            await ValidateTargetAsync(target, label.MaterialId, request.Quantity, cancellationToken);
            // 源余额：这一托货当前在哪、有多少，由库存域自己判断 ——
            // 入库域不该关心"货在哪个暂存位"，那是库存的位置信息
            // 不能用 OrderByDescending(x => x.OnHand.Value)：Quantity 是值对象 + 值转换器，
            // 在表达式树里再取 .Value 属于"属性里再取属性"，EF 无法翻译成 SQL，会在运行期抛错。
            // 一托货在暂存位只有一条余额，按 Id 取最新即可。
            var fromBalance = await inventoryDb.Balances
                .Where(x => x.LabelId == label.Id)
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new DomainException($"标签 {label.LabelCode} 没有任何库存记录，无法上架。");

            if (fromBalance.LocationId == request.ToLocationId)
            {
                throw new DomainException("目标货位与当前货位相同，货没有移动。");
            }

            if (request.Quantity > fromBalance.OnHand.Value)
            {
                throw new DomainException(
                    $"上架数量 {request.Quantity} 超过该货位现存量 {fromBalance.OnHand.Value}。");
            }

            var fromBefore = fromBalance.OnHand.Value;
            fromBalance.Decrease(Quantity.Of(request.Quantity));

            inventoryDb.Transactions.Add(InventoryTransaction.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: fromBalance.WarehouseId,
                zoneId: fromBalance.ZoneId,
                locationId: fromBalance.LocationId,
                moveType: StockMoveType.Putaway,
                quantityDelta: -request.Quantity,
                beforeOnHand: fromBefore,
                sourceType: SourceTypeReceipt,
                sourceNo: request.SourceNo,
                balanceId: fromBalance.Id,
                batchNo: label.BatchNo,
                sourceLineNo: request.SourceLineNo,
                remark: "上架移出收货暂存位"));

            // 目标货位余额：同一标签、同一状态，可能已存在（分批上架）
            var toBalance = await inventoryDb.Balances
                .FirstOrDefaultAsync(
                    x => x.LabelId == label.Id
                         && x.LocationId == request.ToLocationId
                         && x.Status == fromBalance.Status,
                    cancellationToken);

            if (toBalance is null)
            {
                toBalance = InventoryBalance.Create(
                    labelId: label.Id,
                    materialId: label.MaterialId,
                    warehouseId: target.WarehouseId,
                    zoneId: target.ZoneId,
                    locationId: target.LocationId,
                    batchNo: label.BatchNo,
                    status: fromBalance.Status,
                    expiryDate: label.ExpiryDate);

                inventoryDb.Balances.Add(toBalance);
            }

            var toBefore = toBalance.OnHand.Value;
            toBalance.Increase(Quantity.Of(request.Quantity));

            inventoryDb.Transactions.Add(InventoryTransaction.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: target.WarehouseId,
                zoneId: target.ZoneId,
                locationId: target.LocationId,
                moveType: StockMoveType.Putaway,
                quantityDelta: request.Quantity,
                beforeOnHand: toBefore,
                sourceType: SourceTypeReceipt,
                sourceNo: request.SourceNo,
                balanceId: toBalance.Id == 0 ? null : toBalance.Id,
                batchNo: label.BatchNo,
                sourceLineNo: request.SourceLineNo,
                remark: "上架移入正式货位"));

            return new PutawayStockResult(
                label.Id,
                fromBalance.LocationId,
                fromBalance.Id,
                toBalance.Id,
                toBalance.OnHand.Value);
    }

    /// <summary>
    /// 质检放行：把同一标签的待检余额按结果拆成「可用」与「扣减」。
    /// 与收货/上架一样，不含事务控制：有环境事务就加入，没有就自建。
    /// </summary>
    public async Task<InspectStockResult> InspectAsync(
        InspectStockRequest request,
        CancellationToken cancellationToken)
    {
        if (request.QualifiedQuantity < 0m || request.UnqualifiedQuantity < 0m)
        {
            throw new DomainException("质检数量不能为负数。");
        }

        var total = request.QualifiedQuantity + request.UnqualifiedQuantity;

        if (total <= 0m)
        {
            throw new DomainException("质检数量必须大于 0：合格与不合格不能都是 0。");
        }

        var labelCode = request.LabelCode?.Trim();

        if (string.IsNullOrWhiteSpace(labelCode))
        {
            throw new DomainException("质检放行必须指定标签码。");
        }

        var label = await inventoryDb.Labels
            .FirstOrDefaultAsync(x => x.LabelCode == labelCode, cancellationToken)
            ?? throw new DomainException($"标签 {labelCode} 不存在，无法质检放行。");

        if (transactions.HasActiveTransaction)
        {
            await transactions.EnlistAsync(inventoryDb, cancellationToken);

            var enrolled = await ApplyInspectionAsync(request, label, total, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);

            return enrolled;
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

            var result = await ApplyInspectionAsync(request, label, total, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return result;
        });
    }

    public async Task ConcedeAsync(
        ConcessionStockRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("让步接收回补数量必须大于 0。");
        }

        var labelCode = request.LabelCode?.Trim();

        if (string.IsNullOrWhiteSpace(labelCode))
        {
            throw new DomainException("让步接收回补必须指定标签码。");
        }

        var label = await inventoryDb.Labels
            .FirstOrDefaultAsync(x => x.LabelCode == labelCode, cancellationToken)
            ?? throw new DomainException($"标签 {labelCode} 不存在，无法让步接收。");

        if (transactions.HasActiveTransaction)
        {
            await transactions.EnlistAsync(inventoryDb, cancellationToken);
            await ApplyConcessionAsync(request, label, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            return;
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);
            await ApplyConcessionAsync(request, label, cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        });
    }

    public Task FreezeAsync(StockStatusRequest request, CancellationToken cancellationToken) =>
        ChangeStatusAsync(
            request,
            InventoryStatus.Available,
            InventoryStatus.Frozen,
            StockMoveType.Freeze,
            "冻结：可用转冻结",
            cancellationToken);

    public Task UnfreezeAsync(StockStatusRequest request, CancellationToken cancellationToken) =>
        ChangeStatusAsync(
            request,
            InventoryStatus.Frozen,
            InventoryStatus.Available,
            StockMoveType.Unfreeze,
            "解冻：冻结转可用",
            cancellationToken);

    public Task TransferAsync(StockTransferRequest request, CancellationToken cancellationToken) =>
        MoveToLocationAsync(
            request,
            InventoryStatus.Available,
            InventoryStatus.Available,
            StockMoveType.Transfer,
            "库内移库",
            cancellationToken);

    public Task ReceiveFromTransitAsync(StockTransferRequest request, CancellationToken cancellationToken) =>
        MoveToLocationAsync(
            request,
            InventoryStatus.InTransit,
            InventoryStatus.Available,
            StockMoveType.ReceiveFromTransit,
            "接收确认：在途转可用",
            cancellationToken);

    private async Task ExecuteWriteAsync(Func<CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        if (transactions.HasActiveTransaction)
        {
            await transactions.EnlistAsync(inventoryDb, cancellationToken);
            await write(cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            return;
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);
            await write(cancellationToken);
            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        });
    }

    private async Task<Label> RequireLabelAsync(string? labelCode, CancellationToken cancellationToken)
    {
        var code = labelCode?.Trim();

        if (string.IsNullOrWhiteSpace(code))
        {
            throw new DomainException("库存状态迁移必须指定标签码。");
        }

        return await inventoryDb.Labels.FirstOrDefaultAsync(x => x.LabelCode == code, cancellationToken)
            ?? throw new DomainException($"标签 {code} 不存在，无法做库存状态迁移。");
    }

    private async Task ChangeStatusAsync(
        StockStatusRequest request,
        InventoryStatus from,
        InventoryStatus to,
        StockMoveType moveType,
        string remark,
        CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("库存状态迁移数量必须大于 0。");
        }

        var label = await RequireLabelAsync(request.LabelCode, cancellationToken);

        await ExecuteWriteAsync(
            ct => ApplyChangeStatusAsync(request, label, from, to, moveType, remark, ct),
            cancellationToken);
    }

    private async Task ApplyChangeStatusAsync(
        StockStatusRequest request,
        Label label,
        InventoryStatus from,
        InventoryStatus to,
        StockMoveType moveType,
        string remark,
        CancellationToken cancellationToken)
    {
        var source = await inventoryDb.Balances
            .FirstOrDefaultAsync(x => x.LabelId == label.Id && x.Status == from, cancellationToken)
            ?? throw new DomainException($"标签 {label.LabelCode} 没有 {from} 状态的余额，无法迁移。");

        if (source.OnHand.Value < request.Quantity)
        {
            throw new DomainException($"标签 {label.LabelCode} 的 {from} 余额只有 {source.OnHand.Value}，不足以迁移 {request.Quantity}。");
        }

        var target = await inventoryDb.Balances
            .FirstOrDefaultAsync(
                x => x.LabelId == label.Id
                     && x.LocationId == source.LocationId
                     && x.Status == to,
                cancellationToken);

        if (target is null)
        {
            target = InventoryBalance.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: source.WarehouseId,
                zoneId: source.ZoneId,
                locationId: source.LocationId,
                batchNo: source.BatchNo,
                status: to,
                expiryDate: source.ExpiryDate);
            inventoryDb.Balances.Add(target);
        }

        var sourceBefore = source.OnHand.Value;
        source.Decrease(Quantity.Of(request.Quantity));

        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: label.MaterialId,
            warehouseId: source.WarehouseId,
            zoneId: source.ZoneId,
            locationId: source.LocationId,
            moveType: moveType,
            quantityDelta: -request.Quantity,
            beforeOnHand: sourceBefore,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: source.Id,
            batchNo: label.BatchNo,
            sourceLineNo: request.SourceLineNo,
            remark: $"{remark}：转出"));

        var targetBefore = target.OnHand.Value;
        target.Increase(Quantity.Of(request.Quantity));

        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: label.MaterialId,
            warehouseId: target.WarehouseId,
            zoneId: target.ZoneId,
            locationId: target.LocationId,
            moveType: moveType,
            quantityDelta: request.Quantity,
            beforeOnHand: targetBefore,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: target.Id == 0 ? null : target.Id,
            batchNo: label.BatchNo,
            sourceLineNo: request.SourceLineNo,
            remark: $"{remark}：转入"));
    }

    private async Task MoveToLocationAsync(
        StockTransferRequest request,
        InventoryStatus from,
        InventoryStatus to,
        StockMoveType moveType,
        string remark,
        CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("库存迁移数量必须大于 0。");
        }

        var label = await RequireLabelAsync(request.LabelCode, cancellationToken);

        await ExecuteWriteAsync(
            ct => ApplyMoveToLocationAsync(request, label, from, to, moveType, remark, ct),
            cancellationToken);
    }

    private async Task ApplyMoveToLocationAsync(
        StockTransferRequest request,
        Label label,
        InventoryStatus from,
        InventoryStatus to,
        StockMoveType moveType,
        string remark,
        CancellationToken cancellationToken)
    {
        var source = await inventoryDb.Balances
            .FirstOrDefaultAsync(x => x.LabelId == label.Id && x.Status == from, cancellationToken)
            ?? throw new DomainException($"标签 {label.LabelCode} 没有 {from} 状态的余额，无法迁移。");

        if (source.OnHand.Value < request.Quantity)
        {
            throw new DomainException($"标签 {label.LabelCode} 的 {from} 余额只有 {source.OnHand.Value}，不足以迁移 {request.Quantity}。");
        }

        var targetSlot = await ResolveLocationAsync(request.ToLocationId, cancellationToken);

        if (targetSlot.LocationId == source.LocationId && to == source.Status)
        {
            throw new DomainException("目标货位与源货位相同，货没有移动，不能记为迁移。");
        }

        var target = await inventoryDb.Balances
            .FirstOrDefaultAsync(
                x => x.LabelId == label.Id
                     && x.LocationId == targetSlot.LocationId
                     && x.Status == to,
                cancellationToken);

        if (target is null)
        {
            target = InventoryBalance.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: targetSlot.WarehouseId,
                zoneId: targetSlot.ZoneId,
                locationId: targetSlot.LocationId,
                batchNo: source.BatchNo,
                status: to,
                expiryDate: source.ExpiryDate);
            inventoryDb.Balances.Add(target);
        }

        var sourceBefore = source.OnHand.Value;
        source.Decrease(Quantity.Of(request.Quantity));

        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: label.MaterialId,
            warehouseId: source.WarehouseId,
            zoneId: source.ZoneId,
            locationId: source.LocationId,
            moveType: moveType,
            quantityDelta: -request.Quantity,
            beforeOnHand: sourceBefore,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: source.Id,
            batchNo: label.BatchNo,
            sourceLineNo: request.SourceLineNo,
            remark: $"{remark}：转出"));

        var targetBefore = target.OnHand.Value;
        target.Increase(Quantity.Of(request.Quantity));

        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: label.MaterialId,
            warehouseId: target.WarehouseId,
            zoneId: target.ZoneId,
            locationId: target.LocationId,
            moveType: moveType,
            quantityDelta: request.Quantity,
            beforeOnHand: targetBefore,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: target.Id == 0 ? null : target.Id,
            batchNo: label.BatchNo,
            sourceLineNo: request.SourceLineNo,
            remark: $"{remark}：转入"));
    }

    public async Task FreezeRejectionAsync(
        ConcessionStockRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("拒收转冻结数量必须大于 0。");
        }

        var label = await RequireLabelAsync(request.LabelCode, cancellationToken);

        await ExecuteWriteAsync(
            ct => ApplyAddBalanceAsync(
                request,
                label,
                InventoryStatus.Frozen,
                StockMoveType.Freeze,
                "拒收转冻结待退",
                ct),
            cancellationToken);
    }

    private async Task ApplyAddBalanceAsync(
        ConcessionStockRequest request,
        Label label,
        InventoryStatus status,
        StockMoveType moveType,
        string remark,
        CancellationToken cancellationToken)
    {
        var template = await inventoryDb.Balances
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.LabelId == label.Id, cancellationToken)
            ?? throw new DomainException($"标签 {label.LabelCode} 没有库存余额，无法回补。");

        var target = await inventoryDb.Balances
            .FirstOrDefaultAsync(
                x => x.LabelId == label.Id
                     && x.LocationId == template.LocationId
                     && x.Status == status,
                cancellationToken);

        if (target is null)
        {
            target = InventoryBalance.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: template.WarehouseId,
                zoneId: template.ZoneId,
                locationId: template.LocationId,
                batchNo: template.BatchNo,
                status: status,
                expiryDate: template.ExpiryDate);
            inventoryDb.Balances.Add(target);
        }

        var before = target.OnHand.Value;
        target.Increase(Quantity.Of(request.Quantity));

        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: label.MaterialId,
            warehouseId: target.WarehouseId,
            zoneId: target.ZoneId,
            locationId: target.LocationId,
            moveType: moveType,
            quantityDelta: request.Quantity,
            beforeOnHand: before,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: target.Id == 0 ? null : target.Id,
            batchNo: label.BatchNo,
            sourceLineNo: request.SourceLineNo,
            remark: remark));
    }

    private async Task ApplyConcessionAsync(
        ConcessionStockRequest request,
        Label label,
        CancellationToken cancellationToken)
    {
        // 用该标签任意一条余额当"地址模板"：货位、仓库、库区、批次、效期都从它继承。
        // 质检后待检余额仍存在（OnHand=0），所以模板一定找得到。
        var template = await inventoryDb.Balances
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.LabelId == label.Id, cancellationToken)
            ?? throw new DomainException($"标签 {label.LabelCode} 没有库存余额，无法让步接收。");

        var available = await inventoryDb.Balances
            .FirstOrDefaultAsync(
                x => x.LabelId == label.Id
                     && x.LocationId == template.LocationId
                     && x.Status == InventoryStatus.Available,
                cancellationToken);

        if (available is null)
        {
            available = InventoryBalance.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: template.WarehouseId,
                zoneId: template.ZoneId,
                locationId: template.LocationId,
                batchNo: template.BatchNo,
                status: InventoryStatus.Available,
                expiryDate: template.ExpiryDate);
            inventoryDb.Balances.Add(available);
        }

        var before = available.OnHand.Value;
        available.Increase(Quantity.Of(request.Quantity));

        // 复用质检放行流水类型：让步接收在业务上就是"不合格特批放行"，
        // 新增 MoveType 会要求改数据库 CHECK 约束，代价大于收益；
        // 具体原因写进 remark，报表和审计仍可区分。
        inventoryDb.Transactions.Add(InventoryTransaction.Create(
            labelId: label.Id,
            materialId: label.MaterialId,
            warehouseId: available.WarehouseId,
            zoneId: available.ZoneId,
            locationId: available.LocationId,
            moveType: StockMoveType.InspectionPass,
            quantityDelta: request.Quantity,
            beforeOnHand: before,
            sourceType: SourceTypeReceipt,
            sourceNo: request.SourceNo,
            balanceId: available.Id == 0 ? null : available.Id,
            batchNo: label.BatchNo,
            sourceLineNo: request.SourceLineNo,
            remark: "让步接收：不合格特批转可用"));
    }

    /// <summary>
    /// 质检的核心写入：待检余额 → 可用余额 / 扣减。
    /// 每次余额变动都配一条流水，这是对账能算出 0 差异的唯一保证。
    /// </summary>
    private async Task<InspectStockResult> ApplyInspectionAsync(
        InspectStockRequest request,
        Label label,
        decimal total,
        CancellationToken cancellationToken)
    {
        var inspection = await inventoryDb.Balances
            .FirstOrDefaultAsync(
                x => x.LabelId == label.Id && x.Status == InventoryStatus.Inspection,
                cancellationToken)
            ?? throw new DomainException(
                $"标签 {label.LabelCode} 没有待检库存：可能已经质检过，或该物料免检。");

        if (total > inspection.OnHand.Value)
        {
            throw new DomainException(
                $"质检数量 {total} 超过待检数量 {inspection.OnHand.Value}。");
        }

        decimal availableAfter = 0m;

        // ── 合格部分：待检 → 可用（同标签、同货位、同批次，只是状态不同）
        if (request.QualifiedQuantity > 0m)
        {
            var available = await inventoryDb.Balances
                .FirstOrDefaultAsync(
                    x => x.LabelId == label.Id
                         && x.LocationId == inspection.LocationId
                         && x.Status == InventoryStatus.Available,
                    cancellationToken);

            if (available is null)
            {
                available = InventoryBalance.Create(
                    labelId: label.Id,
                    materialId: label.MaterialId,
                    warehouseId: inspection.WarehouseId,
                    zoneId: inspection.ZoneId,
                    locationId: inspection.LocationId,
                    batchNo: inspection.BatchNo,
                    status: InventoryStatus.Available,
                    expiryDate: inspection.ExpiryDate);

                inventoryDb.Balances.Add(available);
            }

            var inspectionBefore = inspection.OnHand.Value;
            inspection.Decrease(Quantity.Of(request.QualifiedQuantity));

            inventoryDb.Transactions.Add(InventoryTransaction.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: inspection.WarehouseId,
                zoneId: inspection.ZoneId,
                locationId: inspection.LocationId,
                moveType: StockMoveType.InspectionPass,
                quantityDelta: -request.QualifiedQuantity,
                beforeOnHand: inspectionBefore,
                sourceType: SourceTypeReceipt,
                sourceNo: request.SourceNo,
                balanceId: inspection.Id,
                batchNo: label.BatchNo,
                sourceLineNo: request.SourceLineNo,
                remark: "质检合格：待检转出"));

            var availableBefore = available.OnHand.Value;
            available.Increase(Quantity.Of(request.QualifiedQuantity));

            inventoryDb.Transactions.Add(InventoryTransaction.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: available.WarehouseId,
                zoneId: available.ZoneId,
                locationId: available.LocationId,
                moveType: StockMoveType.InspectionPass,
                quantityDelta: request.QualifiedQuantity,
                beforeOnHand: availableBefore,
                sourceType: SourceTypeReceipt,
                sourceNo: request.SourceNo,
                balanceId: available.Id == 0 ? null : available.Id,
                batchNo: label.BatchNo,
                sourceLineNo: request.SourceLineNo,
                remark: "质检合格：转入可用"));

            availableAfter = available.OnHand.Value;
        }

        // ── 不合格部分：直接扣减。实物走拒收单退运，系统不留账。
        // 为什么不转 Frozen？冻结功能（S-B1）还没落地，转过去会变成"冻着但没人能解"。
        if (request.UnqualifiedQuantity > 0m)
        {
            var before = inspection.OnHand.Value;
            inspection.Decrease(Quantity.Of(request.UnqualifiedQuantity));

            inventoryDb.Transactions.Add(InventoryTransaction.Create(
                labelId: label.Id,
                materialId: label.MaterialId,
                warehouseId: inspection.WarehouseId,
                zoneId: inspection.ZoneId,
                locationId: inspection.LocationId,
                moveType: StockMoveType.RejectOut,
                quantityDelta: -request.UnqualifiedQuantity,
                beforeOnHand: before,
                sourceType: SourceTypeReceipt,
                sourceNo: request.SourceNo,
                balanceId: inspection.Id,
                batchNo: label.BatchNo,
                sourceLineNo: request.SourceLineNo,
                remark: "质检不合格：扣减并生成拒收单"));
        }

        return new InspectStockResult(label.Id, availableAfter, inspection.OnHand.Value);
    }

    /// <summary>
    /// 上架目标校验：库区类型、容量、混放。
    ///
    /// 这三条以前都没做 —— 结果是可以把货上架到收货区甚至在途区，
    /// 也可以把 100 件塞进限容 5 件的货位，系统全都不吭声。
    /// </summary>
    private async Task ValidateTargetAsync(
        ReceivingSlot target,
        long materialId,
        decimal quantity,
        CancellationToken cancellationToken)
    {
        var location = await masterDataDb.Locations
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == target.LocationId, cancellationToken)
            ?? throw new DomainException($"货位 {target.LocationId} 不存在，不能作为上架目标。");

        var zoneType = await masterDataDb.Zones
            .AsNoTracking()
            .Where(x => x.Id == location.ZoneId)
            .Select(x => (int)x.ZoneType)
            .FirstOrDefaultAsync(cancellationToken);

        // 只允许存储区(2)与拣货区(3)：收货区、发货区、在途区、不良品区都不能当存储位
        if (zoneType is not (2 or 3))
        {
            throw new DomainException(
                $"货位 {location.LocationCode} 所在库区类型为 {zoneType}，只有存储区或拣货区才能作为上架目标。");
        }

        var rows = await inventoryDb.Balances
            .AsNoTracking()
            .Where(x => x.LocationId == target.LocationId)
            .Select(x => new { x.MaterialId, x.OnHand })
            .ToListAsync(cancellationToken);

        if (!location.IsMixAllowed
            && rows.Any(row => row.MaterialId != materialId && row.OnHand.Value > 0m))
        {
            throw new DomainException(
                $"货位 {location.LocationCode} 不允许混放，且已有其他物料，不能上架。");
        }

        var max = location.MaxCapacity.Value;

        // 0 表示不限制 —— 这是建表时的约定，不是"容量为零"
        if (max > 0m)
        {
            var occupied = rows.Sum(row => row.OnHand.Value);

            if (occupied + quantity > max)
            {
                throw new DomainException(
                    $"货位 {location.LocationCode} 容量不足：已占 {occupied}，上限 {max}，本次上架 {quantity}。");
            }
        }
    }

    /// <summary>按货位 Id 反查它所属的仓库与库区（目标货位需要现查）。</summary>
    private async Task<ReceivingSlot> ResolveLocationAsync(long locationId, CancellationToken cancellationToken)
    {
        var row = await (
                from loc in masterDataDb.Locations.AsNoTracking()
                join zone in masterDataDb.Zones.AsNoTracking() on loc.ZoneId equals zone.Id
                where loc.Id == locationId && loc.IsActive
                select new { LocationId = loc.Id, zone.WarehouseId, zone.Id })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null
            ? throw new DomainException($"货位 {locationId} 不存在或已停用，不能作为上架目标。")
            : new ReceivingSlot(row.LocationId, row.WarehouseId, row.Id);
    }

    /// <summary>
    /// 解析收货暂存位：该仓库下类型为「收货区」且启用的货位，取拣货顺序最小的那个。
    ///
    /// 找不到就抛出带行动指引的异常，而不是悄悄记到随便一个货位 ——
    /// 记错位置比失败更糟：失败会有人来问，记错要等盘点才发现。
    /// </summary>
    private async Task<ReceivingSlot> ResolveReceivingLocationAsync(long warehouseId, CancellationToken cancellationToken)
    {
        // 货位本身不存 WarehouseId（仓库归属在库区上），所以一并把库区信息取回来，
        // 免得后面再查一次库区
        var row = await (
                from loc in masterDataDb.Locations.AsNoTracking()
                join zone in masterDataDb.Zones.AsNoTracking() on loc.ZoneId equals zone.Id
                where zone.WarehouseId == warehouseId
                      && zone.ZoneType == ZoneType.Receiving
                      && zone.IsActive
                      && loc.IsActive
                orderby loc.PickSequence, loc.Id
                select new { LocationId = loc.Id, zone.WarehouseId, zone.Id })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null
            ? throw new DomainException(
                $"仓库 {warehouseId} 没有配置启用的收货暂存位（库区类型为「收货区」的货位），无法收货。请先在主数据里维护。")
            : new ReceivingSlot(row.LocationId, row.WarehouseId, row.Id);
    }

    /// <summary>收货暂存位及其所属仓库/库区。用一个小的只读记录表达，避免多次查询。</summary>
    private sealed record ReceivingSlot(long LocationId, long WarehouseId, long ZoneId);

    private static LabelSourceType MapSourceType(byte sourceType) => sourceType switch
    {
        1 => LabelSourceType.Purchase,
        2 => LabelSourceType.Production,
        3 => LabelSourceType.Return,
        _ => throw new DomainException($"来源类型 {sourceType} 无法映射到标签来源。")
    };
}
