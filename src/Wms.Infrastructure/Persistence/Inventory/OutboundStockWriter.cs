using Microsoft.EntityFrameworkCore;
using Wms.Application.Outbound;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.MasterData;
using Wms.Infrastructure.Persistence.Transactions;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 出库的库存记账实现（当前只有分配）。
///
/// 分配是"只加 Allocated、不动 OnHand"的操作：物理货还在货架上，只是承诺给某张单了。
/// 这也是为什么分配**不写流水** —— 流水记录的是数量变动，而分配没让任何货位上的货变多变少。
///
/// 为什么提供批量分配？一张要料单有三行，逐行分配就是三个事务：
/// 第三行分不到货时，前两行已经 commit，库存被占着而单据没成立，只能人工释放。
/// 批量把多行放进同一事务，全成功或全回滚。
/// </summary>
internal sealed class OutboundStockWriter(
    InventoryDbContext inventoryDb,
    MasterDataDbContext masterDataDb,
    ITransactionCoordinator transactions) : IOutboundStockWriter
{
    private readonly ITransactionCoordinator _transactions = transactions;

    public async Task<AllocateResult> AllocateAsync(AllocateRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("分配数量必须大于 0。");
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

                var result = await AllocateCoreAsync(request, cancellationToken);

                await inventoryDb.SaveChangesAsync(cancellationToken);
                await scope.CommitAsync(cancellationToken);

                return result;
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("库存已被其他单据同时占用，本次分配未生效，请刷新后重试。");
        }
    }

    public async Task<IReadOnlyList<AllocateResult>> AllocateBatchAsync(
        IReadOnlyList<AllocateRequest> requests,
        CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        try
        {
            // 建单链路已经开了环境事务：这里必须加入同一个事务，
            // 否则"占用成功、单据失败"时外层回滚不到库存，仍会留下孤儿占用。
            if (_transactions.HasActiveTransaction)
            {
                await _transactions.EnlistAsync(inventoryDb, cancellationToken);

                var enlisted = new List<AllocateResult>(requests.Count);

                foreach (var request in requests)
                {
                    enlisted.Add(await AllocateCoreAsync(request, cancellationToken));
                }

                await inventoryDb.SaveChangesAsync(cancellationToken);
                return enlisted;
            }

            return await strategy.ExecuteAsync(async () =>
            {
                await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

                var results = new List<AllocateResult>(requests.Count);

                foreach (var request in requests)
                {
                    results.Add(await AllocateCoreAsync(request, cancellationToken));
                }

                await inventoryDb.SaveChangesAsync(cancellationToken);
                await scope.CommitAsync(cancellationToken);

                return (IReadOnlyList<AllocateResult>)results;
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            // 并发扣减时，后提交的事务会因为 RowVersion 不匹配而失败。
            // 这不是系统故障，而是"你抢的货刚被别人占了"——
            // 转成业务异常让前端提示"库存已变化，请刷新重试"，
            // 而不是抛一个 500 让用户以为系统坏了。
            throw new DomainException("库存已被其他单据同时占用，本次分配未生效，请刷新后重试。");
        }
    }

    public async Task EnsureScannableAsync(
        long materialId,
        long zoneId,
        string labelCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(labelCode))
        {
            throw new DomainException("扫码必须提供标签码。");
        }

        var code = labelCode.Trim();

        var label = await inventoryDb.Labels
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.LabelCode == code, cancellationToken)
            ?? throw new DomainException($"标签 {code} 不存在。");

        if (label.MaterialId != materialId)
        {
            throw new DomainException(
                $"标签 {code} 属于物料 {label.MaterialId}，与任务物料 {materialId} 不符。");
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        if (label.ExpiryDate is { } expiry && expiry < today)
        {
            throw new DomainException($"标签 {code} 已于 {expiry:yyyy-MM-dd} 过期，不能出库。");
        }

        var rows = await inventoryDb.Balances
            .AsNoTracking()
            .Where(x => x.LabelId == label.Id)
            .Select(x => new { x.ZoneId, x.Status, x.OnHand })
            .ToListAsync(cancellationToken);

        // 必须是「本库区 + 可用 + 还有量」：只校验物料不够 ——
        // 同一个物料的货可能被冻结、也可能在别的库区，扫了也拿不到。
        var usable = rows.Any(x =>
            x.ZoneId == zoneId && x.Status == InventoryStatus.Available && x.OnHand.Value > 0m);

        if (!usable)
        {
            throw new DomainException(
                $"标签 {code} 在任务库区没有可用库存（可能已拣完、被冻结或不在该库区）。");
        }
    }

    public async Task<int> ReleaseAsync(string sourceNo, CancellationToken cancellationToken) =>
        await ReleaseCoreAsync(sourceNo, null, cancellationToken);

    public async Task<int> ReleaseLineAsync(string sourceNo, int sourceLineNo, CancellationToken cancellationToken) =>
        await ReleaseCoreAsync(sourceNo, sourceLineNo, cancellationToken);

    private async Task<int> ReleaseCoreAsync(
        string sourceNo,
        int? sourceLineNo,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceNo))
        {
            throw new DomainException("释放占用必须指定来源单号。");
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

            var allocations = await inventoryDb.Allocations
                .Where(x => x.SourceNo == sourceNo
                            && x.Status == AllocationStatus.Active
                            && (sourceLineNo == null || x.SourceLineNo == sourceLineNo))
                .ToListAsync(cancellationToken);

            if (allocations.Count == 0)
            {
                return 0;
            }

            var balanceIds = allocations.Select(x => x.BalanceId).Distinct().ToList();

            var balances = await inventoryDb.Balances
                .Where(x => balanceIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

            var now = DateTime.Now;

            foreach (var allocation in allocations)
            {
                if (!balances.TryGetValue(allocation.BalanceId, out var balance))
                {
                    throw new DomainException(
                        $"占用记录 {allocation.Id} 指向的余额 {allocation.BalanceId} 不存在，数据已损坏。");
                }

                // 只回退**尚未消耗**的部分：已拣出去的货已经变成出库，
                // 按全额释放会把余额的已分配量放到负数（R08）。
                // 旧实现 release(allocation.Quantity) 在"拣了一半再释放"时
                // 要么抛异常、要么把别人的占用一起放掉。
                var remaining = allocation.Quantity.Value - allocation.ConsumedQuantity.Value;

                if (remaining > 0m)
                {
                    balance.Release(Quantity.Of(remaining));
                }

                allocation.Release(now);
            }

            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return allocations.Count;
        });
    }

    public async Task<IssueOutResult> IssueOutAsync(IssueOutRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("拣货数量必须大于 0。");
        }

        if (string.IsNullOrWhiteSpace(request.SourceNo))
        {
            throw new DomainException("拣货出库必须指定来源单号。");
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

            // 只认这张单**这一行**的占用记录。
            // 旧实现只按单号匹配：一张单多行时，拣第 1 行的货会吃掉第 2 行的占用，
            // 表现为"拣 A 料却扣了 B 料的库存"（R01）——账实不符且界面看不出异常。
            var allocations = await inventoryDb.Allocations
                .Where(x => x.SourceNo == request.SourceNo
                            && x.Status == AllocationStatus.Active
                            && (request.SourceLineNo == null || x.SourceLineNo == request.SourceLineNo))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);

            var balanceIds = allocations.Select(x => x.BalanceId).Distinct().ToList();
            var balances = await inventoryDb.Balances
                .Where(x => balanceIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

            // 第二道保险：占用指向的余额必须属于本次拣的物料。
            // 行号缺失（历史数据）时，这里能把"拣错料"当场拦住，而不是静默扣掉别人的库存。
            foreach (var allocation in allocations)
            {
                if (balances.TryGetValue(allocation.BalanceId, out var guard)
                    && guard.MaterialId != request.MaterialId)
                {
                    throw new DomainException(
                        $"占用记录 {allocation.Id} 指向物料 {guard.MaterialId}，" +
                        $"与本次拣货物料 {request.MaterialId} 不一致。");
                }
            }

            var remaining = request.Quantity;
            var affected = 0;

            foreach (var allocation in allocations)
            {
                if (remaining <= 0m)
                {
                    break;
                }

                var unconsumed = allocation.Quantity.Value - allocation.ConsumedQuantity.Value;

                if (unconsumed <= 0m)
                {
                    continue;
                }

                var take = Math.Min(unconsumed, remaining);

                if (!balances.TryGetValue(allocation.BalanceId, out var balance))
                {
                    throw new DomainException($"占用记录 {allocation.Id} 指向的余额不存在，数据已损坏。");
                }

                var before = balance.OnHand.Value;

                // 领域方法同时校验"出库数量 ≤ 已分配"——绕过分配直接出库会在这一层被拦住
                balance.IssueOut(Quantity.Of(take));
                allocation.Consume(Quantity.Of(take));

                inventoryDb.Transactions.Add(InventoryTransaction.Create(
                    labelId: balance.LabelId,
                    materialId: balance.MaterialId,
                    warehouseId: balance.WarehouseId,
                    zoneId: balance.ZoneId,
                    locationId: balance.LocationId,
                    moveType: StockMoveType.PickOut,
                    quantityDelta: -take,
                    beforeOnHand: before,
                    sourceType: 2, // 2 = 拣货出库
                    sourceNo: request.SourceNo,
                    balanceId: balance.Id,
                    batchNo: balance.BatchNo,
                    sourceLineNo: request.SourceLineNo));

                remaining -= take;
                affected++;
            }

            if (remaining > 0m)
            {
                throw new DomainException(
                    $"可用占用不足，还差 {remaining}。请先确认库存分配是否已释放或被其它任务消耗。");
            }

            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return new IssueOutResult(request.MaterialId, request.Quantity, affected);
        });
    }

    public async Task<ShipToTransitResult> ShipToTransitAsync(string sourceNo, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceNo))
        {
            throw new DomainException("发货必须指定来源单号。");
        }

        var strategy = inventoryDb.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var scope = await inventoryDb.Database.BeginTransactionAsync(cancellationToken);

            // 幂等保护：同一张单只允许转一次在途，重复发货是最常见的现场误操作
            var alreadyShipped = await inventoryDb.Transactions
                .AnyAsync(x => x.SourceNo == sourceNo && x.MoveType == StockMoveType.ShipToTransit, cancellationToken);

            if (alreadyShipped)
            {
                throw new DomainException($"单据 {sourceNo} 已转在途，不能重复发货。");
            }

            // 按拣货流水汇总：负数增量取反即为实际拣出的数量，一个标签一组
            var picks = await inventoryDb.Transactions
                .Where(x => x.SourceNo == sourceNo && x.MoveType == StockMoveType.PickOut)
                .Select(x => new { x.LabelId, x.MaterialId, x.BatchNo, x.QuantityDelta })
                .ToListAsync(cancellationToken);

            if (picks.Count == 0)
            {
                throw new DomainException($"单据 {sourceNo} 没有拣货出库记录，无法发货。");
            }

            var transit = await ResolveTransitSlotAsync(cancellationToken);

            var total = 0m;
            var labels = 0;

            foreach (var group in picks.GroupBy(x => x.LabelId))
            {
                var quantity = -group.Sum(x => x.QuantityDelta);

                if (quantity <= 0m)
                {
                    continue;
                }

                var materialId = group.First().MaterialId;
                var batchNo = group.First().BatchNo;

                // 同一标签在在途仓只有一条余额（唯一约束兜底）
                var balance = await inventoryDb.Balances
                    .FirstOrDefaultAsync(
                        x => x.LabelId == group.Key
                             && x.LocationId == transit.LocationId
                             && x.Status == InventoryStatus.InTransit,
                        cancellationToken);

                if (balance is null)
                {
                    balance = InventoryBalance.Create(
                        group.Key,
                        materialId,
                        transit.WarehouseId,
                        transit.ZoneId,
                        transit.LocationId,
                        batchNo,
                        InventoryStatus.InTransit);

                    inventoryDb.Balances.Add(balance);
                }

                var before = balance.OnHand.Value;
                balance.Increase(Quantity.Of(quantity));

                inventoryDb.Transactions.Add(InventoryTransaction.Create(
                    labelId: group.Key,
                    materialId: materialId,
                    warehouseId: transit.WarehouseId,
                    zoneId: transit.ZoneId,
                    locationId: transit.LocationId,
                    moveType: StockMoveType.ShipToTransit,
                    quantityDelta: quantity,
                    beforeOnHand: before,
                    sourceType: 2,
                    sourceNo: sourceNo,
                    balanceId: balance.Id == 0 ? null : balance.Id,
                    batchNo: batchNo));

                total += quantity;
                labels++;
            }

            await inventoryDb.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            return new ShipToTransitResult(sourceNo, total, labels);
        });
    }

    /// <summary>
    /// 解析在途虚仓的库位：仓库 IsVirtual=1、库区类型为「在途」、货位启用。
    /// 找不到就报错而不是退化成随便一个仓库 —— 记错位置比失败更难查。
    /// </summary>
    private async Task<TransitSlot> ResolveTransitSlotAsync(CancellationToken cancellationToken)
    {
        var row = await (
                from warehouse in masterDataDb.Warehouses.AsNoTracking()
                join zone in masterDataDb.Zones.AsNoTracking() on warehouse.Id equals zone.WarehouseId
                join location in masterDataDb.Locations.AsNoTracking() on zone.Id equals location.ZoneId
                where warehouse.IsVirtual
                      && warehouse.IsActive
                      && zone.ZoneType == ZoneType.Transit
                      && zone.IsActive
                      && location.IsActive
                orderby warehouse.Id, location.PickSequence, location.Id
                select new { LocationId = location.Id, zone.WarehouseId, zone.Id })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null
            ? throw new DomainException("没有配置在途虚仓（Warehouse.IsVirtual=1 且存在类型为「在途」的库区与货位），无法发货。")
            : new TransitSlot(row.LocationId, row.WarehouseId, row.Id);
    }

    /// <summary>在途仓的库位坐标。各域各自定义小记录，避免跨类共享内部类型。</summary>
    private sealed record TransitSlot(long LocationId, long WarehouseId, long ZoneId);

    /// <summary>
    /// 单行分配的核心逻辑：不自己开事务、不 SaveChanges —— 由调用方决定事务边界。
    ///
    /// 分配策略是 FIFO（按入库时间升序）：先进来的货先出，减少呆滞。
    /// 只挑「可用」状态的余额 —— 待检、冻结的货不能承诺给任何人。
    /// </summary>
    private async Task<AllocateResult> AllocateCoreAsync(AllocateRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0m)
        {
            throw new DomainException("分配数量必须大于 0。");
        }

        var candidates = await inventoryDb.Balances
            .Where(x => x.MaterialId == request.MaterialId
                        && x.WarehouseId == request.WarehouseId
                        && x.Status == InventoryStatus.Available)
            .OrderBy(x => x.InboundAt)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var remaining = request.Quantity;
        var allocations = new List<AllocationLine>();

        foreach (var balance in candidates)
        {
            if (remaining <= 0m)
            {
                break;
            }

            var available = balance.Available.Value;

            if (available <= 0m)
            {
                continue;
            }

            var take = Math.Min(available, remaining);

            // 领域方法自己再校验一次可用量（防并发漏算）
            balance.Allocate(Quantity.Of(take));

            var allocation = InventoryAllocation.Create(
                balance.Id,
                balance.LabelId,
                Quantity.Of(take),
                AllocationSourceType.PickTask,
                request.SourceNo,
                request.SourceLineNo);

            inventoryDb.Allocations.Add(allocation);

            allocations.Add(new AllocationLine(
                balance.Id,
                balance.LabelId,
                balance.LocationId,
                balance.ZoneId,
                take));

            remaining -= take;
        }

        if (remaining > 0m)
        {
            // 分配不到就整单失败，不允许"部分分配"悄悄通过：
            // 计划员看到"已分配"会以为货齐了，缺的那部分就再没人跟。
            throw new DomainException(
                $"物料 {request.MaterialId} 在仓库 {request.WarehouseId} 的可用库存不足，" +
                $"还差 {remaining}（需要 {request.Quantity}）。");
        }

        return new AllocateResult(request.MaterialId, request.Quantity, allocations);
    }
}
