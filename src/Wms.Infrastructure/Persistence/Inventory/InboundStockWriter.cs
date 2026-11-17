using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Contracts.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.MasterData;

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
    MasterDataDbContext masterDataDb) : IInboundStockWriter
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

        // 关键坑：连接串上配了 EnableRetryOnFailure，它属于"重试执行策略"。
        // 重试策略不允许用户自己开事务（重试时事务已经开过，状态无法还原），
        // 会直接抛：The configured execution strategy ... does not support user-initiated transactions。
        // 正确做法是把整段操作交给执行策略包裹，让它作为一个可重试单元统一提交/回滚。
        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
        await using var transactionScope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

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

        await inventoryDb.SaveChangesAsync(cancellationToken);
        await transactionScope.CommitAsync(cancellationToken);

        return new ReceiveInResult(label.Id, balance.Id, balance.OnHand.Value, (byte)status);
        });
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
