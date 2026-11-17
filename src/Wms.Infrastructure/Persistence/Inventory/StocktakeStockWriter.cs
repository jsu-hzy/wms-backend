using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inventory;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 盘点过账实现：以实盘数为准调平余额，并写盘盈/盘亏流水。
///
/// 两个必须坚持的原则：
/// 1. **整单一个事务**：盘 100 条只成功了 50 条，账会比不盘更乱；
/// 2. **差异必须留流水**：盘盈盘亏是"账面被修正"，是最需要审计的变动，
///    不留流水的话，事后没人能解释库存为什么凭空变了。
/// </summary>
internal sealed class StocktakeStockWriter(InventoryDbContext inventoryDb) : IStocktakeStockWriter
{
    public async Task<StocktakePostResult> PostAsync(
        StocktakePostRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SourceNo))
        {
            throw new DomainException("盘点过账必须指定盘点单号。");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            throw new DomainException("盘点单没有明细，无法过账。");
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

                var balanceIds = request.Lines.Select(x => x.BalanceId).Distinct().ToList();

                var balances = await inventoryDb.Balances
                    .Where(x => balanceIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, cancellationToken);

                // 幂等保护：同一张盘点单不能重复过账，否则差异会被重复叠加
                var alreadyPosted = await inventoryDb.Transactions
                    .AnyAsync(x => x.SourceNo == request.SourceNo, cancellationToken);

                if (alreadyPosted)
                {
                    throw new DomainException($"盘点单 {request.SourceNo} 已过账，不能重复提交。");
                }

                var adjusted = 0;
                var gain = 0m;
                var loss = 0m;

                foreach (var line in request.Lines)
                {
                    if (!balances.TryGetValue(line.BalanceId, out var balance))
                    {
                        throw new DomainException($"余额 {line.BalanceId} 不存在，盘点数据已过期，请重新生成盘点单。");
                    }

                    if (line.CountedQuantity < 0m)
                    {
                        throw new DomainException($"实盘数量不能为负（余额 {line.BalanceId}）。");
                    }

                    var bookQuantity = balance.OnHand.Value;
                    var delta = line.CountedQuantity - bookQuantity;

                    if (delta == 0m)
                    {
                        // 账实相符，不产生变动，也不写流水（写 0 增量会被领域规则拒绝）
                        continue;
                    }

                    // 冻结/分配中的货被盘亏时，AdjustByStocktake 只动 OnHand，
                    // 如果调完 OnHand < Allocated，说明有单据占着已经不存在的货 —— 必须拦下
                    balance.AdjustByStocktake(delta);

                    if (balance.OnHand.Value < balance.Allocated.Value)
                    {
                        throw new DomainException(
                            $"余额 {balance.Id} 盘亏后现存量 {balance.OnHand.Value} 小于已分配 {balance.Allocated.Value}，" +
                            "请先释放相关占用再盘点。");
                    }

                    inventoryDb.Transactions.Add(InventoryTransaction.Create(
                        labelId: balance.LabelId,
                        materialId: balance.MaterialId,
                        warehouseId: balance.WarehouseId,
                        zoneId: balance.ZoneId,
                        locationId: balance.LocationId,
                        // 盘盈盘亏共用 StocktakeAdjust，靠 QuantityDelta 的正负区分 ——
                        // 拆成两个枚举值没必要，查流水时看符号即可
                        moveType: StockMoveType.StocktakeAdjust,
                        quantityDelta: delta,
                        beforeOnHand: bookQuantity,
                        sourceType: 3, // 3 = 盘点单
                        sourceNo: request.SourceNo,
                        balanceId: balance.Id,
                        batchNo: balance.BatchNo,
                        remark: line.Remark));

                    adjusted++;

                    if (delta > 0m)
                    {
                        gain += delta;
                    }
                    else
                    {
                        loss += -delta;
                    }
                }

                await inventoryDb.SaveChangesAsync(cancellationToken);
                await scope.CommitAsync(cancellationToken);

                return new StocktakePostResult(request.SourceNo, adjusted, gain, loss);
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("盘点过账期间库存被其他操作改动，本次过账未生效，请重新盘点。");
        }
    }
}
