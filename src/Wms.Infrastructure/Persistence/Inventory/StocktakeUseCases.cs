using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Application.Stocktake;
using Wms.Contracts.Stocktake;
using Wms.Domain.Common;
using Wms.Domain.Stocktake;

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
    IStocktakeStockWriter stockWriter) : IStocktakeUseCases
{
    private readonly InventoryDbContext _db = db;
    private readonly IStocktakeStockWriter _stockWriter = stockWriter;

    public async Task<long> CreatePlanAsync(CreateStocktakePlanRequest request, CancellationToken cancellationToken)
    {
        var planNo = request.PlanNo?.Trim();

        if (string.IsNullOrWhiteSpace(planNo))
        {
            throw new DomainException("盘点计划单号不能为空。");
        }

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
        await _db.SaveChangesAsync(cancellationToken);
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

        plan.Complete(DateTime.Now);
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
