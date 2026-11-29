using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wms.Application.Common;
using Wms.Application.Inventory;
using Wms.Application.Stocktake;
using Wms.Contracts.Stocktake;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Domain.Stocktake;
using Wms.Infrastructure.Persistence.MasterData;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 盘点用例实现。
///
/// 与库存表同处一个 DbContext（<see cref="InventoryDbContext"/>）是有意的：
/// 建计划要读余额打快照，过账要改余额 + 改盘点行状态，
/// 放同一个上下文才能在一个事务里完成，避免"库存改了、盘点单没标已过账"。
///
/// 但**调整库存仍然只走 <see cref="IStocktakeStockWriter"/>** ——
/// 它是库存写入口的唯一实现，这里的上下文只用来读余额与维护盘点单据。
/// </summary>
internal sealed class StocktakeUseCases(
    InventoryDbContext db,
    MasterDataDbContext masterData,
    IStocktakeStockWriter stockWriter,
    ICurrentUserProvider currentUser,
    INumberGenerator numbers) : IStocktakeUseCases
{
    private readonly InventoryDbContext _db = db;
    private readonly MasterDataDbContext _masterData = masterData;
    private readonly IStocktakeStockWriter _stockWriter = stockWriter;
    private readonly ICurrentUserProvider _currentUser = currentUser;
    private readonly INumberGenerator _numbers = numbers;

    public async Task<long> CreatePlanAsync(CreateStocktakePlanRequest request, CancellationToken cancellationToken)
    {
        var planNo = string.IsNullOrWhiteSpace(request.PlanNo)
            ? await _numbers.NextAsync("STOCK", cancellationToken)
            : request.PlanNo.Trim();

        if (await _db.StocktakePlans.AnyAsync(x => x.PlanNo == planNo, cancellationToken))
        {
            throw new DomainException($"盘点计划 {planNo} 已存在。");
        }

        var plan = StocktakePlan.Create(
            planNo,
            request.WarehouseId,
            request.PlannedDate,
            (StocktakeMode)request.StocktakeMode,
            request.BlindCount,
            request.PlanName,
            request.ZoneId,
            request.Remark);

        // 快照：把当前余额固化成盘点行
        var balancesQuery = _db.Balances
            .AsNoTracking()
            .Where(x => x.WarehouseId == request.WarehouseId);

        if (request.ZoneId.HasValue)
        {
            balancesQuery = balancesQuery.Where(x => x.ZoneId == request.ZoneId.Value);
        }

        var balances = await balancesQuery
            .OrderBy(x => x.ZoneId)
            .ThenBy(x => x.LocationId)
            .ToListAsync(cancellationToken);

        if (balances.Count == 0)
        {
            throw new DomainException("该仓库/库区没有库存余额，无需盘点。");
        }

        var snapshotAt = DateTime.Now;

        // 单位在标签上（余额行没有单位列，与表结构一致），一次查回来避免逐行查询
        var labelIds = balances.Select(balance => balance.LabelId).Distinct().ToList();
        var unitByLabel = await _db.Labels
            .AsNoTracking()
            .Where(label => labelIds.Contains(label.Id))
            .ToDictionaryAsync(label => label.Id, label => label.UnitCode, cancellationToken);

        foreach (var zoneGroup in balances.GroupBy(x => x.ZoneId))
        {
            var task = plan.AddTask($"ST{planNo}-{zoneGroup.Key}", zoneGroup.Key);

            foreach (var balance in zoneGroup)
            {
                var unitCode = unitByLabel.TryGetValue(balance.LabelId, out var unit)
                    ? unit
                    : throw new DomainException($"余额 {balance.Id} 的标签 {balance.LabelId} 不存在，无法生成盘点快照。");

                task.AddLine(
                    balance.Id,
                    balance.LabelId,
                    balance.MaterialId,
                    balance.LocationId,
                    unitCode,
                    balance.BatchNo,
                    balance.OnHand,
                    snapshotAt);
            }
        }

        _db.StocktakePlans.Add(plan);
        await _db.SaveChangesAsync(cancellationToken);

        return plan.Id;
    }

    public async Task StartAsync(long planId, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(planId, cancellationToken);

        plan.Start(DateTime.Now);

        // 静态盘点：锁住参与盘点的库区，避免"边盘边动"让快照失真
        if (plan.StocktakeMode == StocktakeMode.Static)
        {
            await SetZoneCountingAsync(plan, counting: true, cancellationToken);
        }

        await WriteSnapshotAsync(plan, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SetZoneCountingAsync(
        StocktakePlan plan,
        bool counting,
        CancellationToken cancellationToken)
    {
        var zoneIds = plan.Tasks.Select(task => task.ZoneId).Distinct().ToList();

        if (zoneIds.Count == 0)
        {
            return;
        }

        var zones = await _masterData.Zones
            .Where(zone => zoneIds.Contains(zone.Id))
            .ToListAsync(cancellationToken);

        foreach (var zone in zones)
        {
            if (counting)
            {
                zone.StartCounting();
            }
            else
            {
                zone.FinishCounting();
            }
        }

        await _masterData.SaveChangesAsync(cancellationToken);
    }

    private async Task WriteSnapshotAsync(StocktakePlan plan, CancellationToken cancellationToken)
    {
        var zoneIds = plan.Tasks.Select(task => task.ZoneId).Distinct().ToList();
        var date = DateOnly.FromDateTime(DateTime.Now);

        // Quantity 是值对象，Sum(x => x.OnHand.Value) 翻译不成 SQL；
        // 先取回余额行再在内存里聚合，快照本来就是低频操作。
        var balances = await _db.Balances
            .AsNoTracking()
            .Where(x => x.WarehouseId == plan.WarehouseId && zoneIds.Contains(x.ZoneId))
            .ToListAsync(cancellationToken);

        var rows = balances
            .GroupBy(x => new { x.MaterialId, x.WarehouseId })
            .Select(g => new
            {
                g.Key.MaterialId,
                g.Key.WarehouseId,
                OnHand = g.Sum(x => x.OnHand.Value),
                Allocated = g.Sum(x => x.Allocated.Value),
                Frozen = g.Sum(x => x.Frozen.Value)
            })
            .ToList();

        if (rows.Count == 0)
        {
            return;
        }

        var existingKeys = await _db.InventorySnapshots
            .AsNoTracking()
            .Where(x => x.SnapshotDate == date && x.WarehouseId == plan.WarehouseId)
            .Select(x => x.MaterialId)
            .ToListAsync(cancellationToken);

        var existing = existingKeys.ToHashSet();
        var now = DateTime.Now;

        foreach (var row in rows.Where(x => !existing.Contains(x.MaterialId)))
        {
            _db.InventorySnapshots.Add(InventorySnapshot.Create(
                date,
                row.MaterialId,
                row.WarehouseId,
                row.OnHand,
                row.Allocated,
                row.Frozen,
                now));
        }
    }

    public async Task RecordCountAsync(long planId, RecordCountRequest request, CancellationToken cancellationToken)
    {
        if (request.CountedQuantity < 0m)
        {
            throw new DomainException("实盘数量不能为负。");
        }

        var plan = await LoadAsync(planId, cancellationToken);
        var line = plan.GetLine(request.LineId);

        line.RecordCount(Quantity.Of(request.CountedQuantity), request.OperatorId, DateTime.Now);

        // 计划还在新建状态时录数，说明用户跳过了"开始"，这里顺手推进状态
        if (plan.Status == StocktakePlanStatus.Created)
        {
            plan.Start(DateTime.Now);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<long> AddUnbookedLineAsync(
        long planId,
        AddStocktakeLineRequest request,
        CancellationToken cancellationToken)
    {
        if (request.CountedQuantity < 0m)
        {
            throw new DomainException("账外货实盘数量不能为负。");
        }

        if (string.IsNullOrWhiteSpace(request.UnitCode))
        {
            throw new DomainException("账外货必须指定单位。");
        }

        var zoneId = await _masterData.Locations
            .AsNoTracking()
            .Where(x => x.Id == request.LocationId)
            .Select(x => (long?)x.ZoneId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new DomainException($"货位 {request.LocationId} 不存在，无法录入账外货。");

        var plan = await LoadAsync(planId, cancellationToken);

        if (plan.Status is not (StocktakePlanStatus.Created or StocktakePlanStatus.InProgress))
        {
            throw new DomainException($"计划当前为 {plan.Status}，不能再录入账外货。");
        }

        var task = plan.Tasks.FirstOrDefault(x => x.ZoneId == zoneId)
            ?? plan.AddTask($"ST{plan.PlanNo}-{zoneId}", zoneId);

        var now = DateTime.Now;
        var line = task.AddLine(
            balanceId: null,
            labelId: null,
            materialId: request.MaterialId,
            locationId: request.LocationId,
            unitCode: request.UnitCode.Trim(),
            batchNo: request.BatchNo,
            bookQuantity: Quantity.Of(0m),
            snapshotAt: now);

        line.RecordCount(Quantity.Of(request.CountedQuantity), countedBy: null, countedAt: now);

        await _db.SaveChangesAsync(cancellationToken);
        return line.Id;
    }

    public async Task RecheckAsync(
        long planId,
        long lineId,
        RecheckRequest request,
        CancellationToken cancellationToken)
    {
        if (request.RecheckQuantity < 0m)
        {
            throw new DomainException("复盘数量不能为负。");
        }

        var plan = await LoadAsync(planId, cancellationToken);
        var line = plan.GetLine(lineId);

        line.Recheck(Quantity.Of(request.RecheckQuantity), request.OperatorId, DateTime.Now);

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<StocktakePostResultDto> PostAsync(long planId, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(planId, cancellationToken);

        if (plan.Status != StocktakePlanStatus.InProgress)
        {
            throw new DomainException($"计划当前为 {plan.Status}，只有进行中可以过账。");
        }

        var diffLines = plan.AllLines
            .Where(line => line.HasVariance && line.BalanceId.HasValue)
            .ToList();

        // 先动库存（Writer 内部一个事务，且按单号幂等，重复过账会被拒绝）
        var result = diffLines.Count == 0
            ? new StocktakePostResult(plan.PlanNo, 0, 0m, 0m)
            : await _stockWriter.PostAsync(
                new StocktakePostRequest(
                    plan.PlanNo,
                    diffLines
                        .Select(line => new StocktakePostLine(
                            line.BalanceId!.Value,
                            line.CountedQuantity!.Value.Value,
                            // 快照与录入时点一起传：过账要按「实盘 − 快照 − 期间变动」算，
                            // 只传实盘数就只能拿当前现存去减，会把盘点后的真实出入库抹平
                            BookQuantity: line.BookQuantity.Value,
                            SnapshotAt: line.SnapshotAt,
                            CountedAt: line.CountedAt,
                            Remark: $"账面 {line.BookQuantity.Value} → 实盘 {line.CountedQuantity.Value.Value}"))
                        .ToList()),
                cancellationToken);

        // 库存改完再回写盘点行与计划状态
        foreach (var line in plan.AllLines.Where(line => line.CountedQuantity is not null))
        {
            line.MarkPosted();
        }

        // 差异行必须留下审计：三个月后要能回答"这 5 件是谁盘、谁过账、从多少改到多少"
        var operatorName = _currentUser.UserName;
        var now = DateTime.Now;

        foreach (var line in diffLines)
        {
            _db.AuditLogs.Add(AuditLog.Create(
                entityName: "StocktakeLine",
                entityId: line.Id.ToString(),
                actionType: AuditActionType.Update,
                oldValue: JsonSerializer.Serialize(new { Book = line.BookQuantity.Value }),
                newValue: JsonSerializer.Serialize(new
                {
                    Counted = line.CountedQuantity?.Value,
                    Recheck = line.RecheckQuantity?.Value
                }),
                operatorId: null,
                operatorName: operatorName,
                ipAddress: null,
                occurredAt: now));
        }

        plan.Complete(DateTime.Now);

        if (plan.StocktakeMode == StocktakeMode.Static)
        {
            await SetZoneCountingAsync(plan, counting: false, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return new StocktakePostResultDto(plan.PlanNo, result.AdjustedLines, result.GainQuantity, result.LossQuantity);
    }

    public async Task<IReadOnlyList<StocktakePlanDto>> ListAsync(
        byte? status,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.StocktakePlans
            .AsNoTracking()
            .Include(x => x.Tasks)
            .ThenInclude(task => task.Lines)
            .AsQueryable();

        if (status.HasValue)
        {
            var target = (StocktakePlanStatus)status.Value;
            query = query.Where(x => x.Status == target);
        }

        var plans = await query
            .OrderByDescending(x => x.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        return plans.Select(Map).ToList();
    }

    public async Task<StocktakePlanDto?> GetAsync(long planId, CancellationToken cancellationToken)
    {
        var plan = await _db.StocktakePlans
            .AsNoTracking()
            .Include(x => x.Tasks)
            .ThenInclude(task => task.Lines)
            .FirstOrDefaultAsync(x => x.Id == planId, cancellationToken);

        return plan is null ? null : Map(plan);
    }

    private async Task<StocktakePlan> LoadAsync(long planId, CancellationToken cancellationToken) =>
        await _db.StocktakePlans
            .Include(x => x.Tasks)
            .ThenInclude(task => task.Lines)
            .FirstOrDefaultAsync(x => x.Id == planId, cancellationToken)
        ?? throw new DomainException($"盘点计划 {planId} 不存在。");

    private static StocktakePlanDto Map(StocktakePlan plan)
    {
        var allLines = plan.AllLines.ToList();
        var counted = allLines.Count(line => line.CountedQuantity is not null);
        var variance = allLines.Count(line => line.HasVariance);

        // 盲盘：未完成前连"账面数"和"差异"都不返回。
        // 前端隐藏字段没有意义 —— 打开开发者工具就能看到（R17）。
        // 完成（已过账）之后才放开，供事后审计对账。
        var masked = plan.BlindCount && plan.Status != StocktakePlanStatus.Completed;

        return new StocktakePlanDto(
            plan.Id,
            plan.PlanNo,
            plan.PlanName,
            plan.WarehouseId,
            plan.ZoneId,
            (byte)plan.Status,
            (byte)plan.StocktakeMode,
            plan.BlindCount,
            plan.PlannedDate,
            allLines.Count,
            counted,
            variance,
            plan.Tasks
                .OrderBy(task => task.ZoneId)
                .Select(task => new StocktakeTaskDto(
                    task.Id,
                    task.TaskNo,
                    task.ZoneId,
                    (byte)task.Status,
                    task.Lines
                        .OrderBy(line => line.LocationId)
                        .Select(line => new StocktakeLineDto(
                            line.Id,
                            line.BalanceId,
                            line.MaterialId,
                            line.LocationId,
                            line.BatchNo,
                            line.UnitCode,
                            masked ? null : line.BookQuantity.Value,
                            line.CountedQuantity?.Value,
                            masked ? null : line.VarianceQuantity,
                            (byte)line.Status))
                        .ToList()))
                .ToList());
    }
}
