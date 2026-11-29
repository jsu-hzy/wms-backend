namespace Wms.Contracts.Stocktake;

/// <summary>新建盘点计划请求。</summary>
/// <param name="PlanNo">计划单号。</param>
/// <param name="WarehouseId">盘点仓库。</param>
/// <param name="PlannedDate">计划日期。</param>
/// <param name="ZoneId">限定库区（为空表示整仓）。</param>
/// <param name="StocktakeMode">1 静态（冻结库区） 2 动态。</param>
/// <param name="BlindCount">是否盲盘（不显示账面数）。</param>
/// <param name="PlanName">计划名称。</param>
/// <param name="Remark">备注。</param>
public sealed record CreateStocktakePlanRequest(
    string PlanNo,
    long WarehouseId,
    DateOnly PlannedDate,
    long? ZoneId = null,
    byte StocktakeMode = 2,
    bool BlindCount = false,
    string? PlanName = null,
    string? Remark = null);

/// <summary>录入实盘数请求。</summary>
/// <param name="LineId">盘点行 Id。</param>
/// <param name="CountedQuantity">实盘数量。</param>
/// <param name="OperatorId">盘点人。</param>
public sealed record RecordCountRequest(
    long LineId,
    decimal CountedQuantity,
    long? OperatorId = null);

/// <summary>
/// 录入账外货：盘出了系统账面没有的货。
/// </summary>
/// <param name="MaterialId">物料。</param>
/// <param name="LocationId">实际货位。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="CountedQuantity">实盘数量。</param>
/// <param name="BatchNo">批次。</param>
public sealed record AddStocktakeLineRequest(
    long MaterialId,
    long LocationId,
    string UnitCode,
    decimal CountedQuantity,
    string? BatchNo = null);

/// <summary>复盘请求：第二人复核某行实盘数。</summary>
/// <param name="RecheckQuantity">复核数量。</param>
/// <param name="OperatorId">复核人员工 Id。</param>
public sealed record RecheckRequest(decimal RecheckQuantity, long? OperatorId = null);

/// <summary>盘点行对外形状。</summary>
/// <param name="Id">行 Id。</param>
/// <param name="BalanceId">余额 Id。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="LocationId">货位。</param>
/// <param name="BatchNo">批次。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="BookQuantity">账面快照。</param>
/// <param name="CountedQuantity">实盘数量。</param>
/// <param name="VarianceQuantity">差异（数据库计算列）。</param>
/// <param name="Status">行状态。</param>
public sealed record StocktakeLineDto(
    long Id,
    long? BalanceId,
    long MaterialId,
    long LocationId,
    string? BatchNo,
    string UnitCode,
    decimal? BookQuantity,
    decimal? CountedQuantity,
    decimal? VarianceQuantity,
    byte Status);

/// <summary>盘点任务对外形状。</summary>
/// <param name="Id">任务 Id。</param>
/// <param name="TaskNo">任务号。</param>
/// <param name="ZoneId">库区。</param>
/// <param name="Status">任务状态。</param>
/// <param name="Lines">明细。</param>
public sealed record StocktakeTaskDto(
    long Id,
    string TaskNo,
    long ZoneId,
    byte Status,
    IReadOnlyList<StocktakeLineDto> Lines);

/// <summary>盘点计划对外形状。</summary>
/// <param name="Id">计划 Id。</param>
/// <param name="PlanNo">计划单号。</param>
/// <param name="PlanName">名称。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="ZoneId">库区。</param>
/// <param name="Status">状态。</param>
/// <param name="StocktakeMode">盘点方式。</param>
/// <param name="BlindCount">是否盲盘。</param>
/// <param name="PlannedDate">计划日期。</param>
/// <param name="TotalLines">行数。</param>
/// <param name="CountedLines">已盘行数。</param>
/// <param name="VarianceLines">差异行数。</param>
/// <param name="Tasks">任务明细。</param>
public sealed record StocktakePlanDto(
    long Id,
    string PlanNo,
    string? PlanName,
    long WarehouseId,
    long? ZoneId,
    byte Status,
    byte StocktakeMode,
    bool BlindCount,
    DateOnly PlannedDate,
    int TotalLines,
    int CountedLines,
    int VarianceLines,
    IReadOnlyList<StocktakeTaskDto> Tasks);

/// <summary>过账结果。</summary>
/// <param name="PlanNo">计划单号。</param>
/// <param name="AdjustedLines">调整行数。</param>
/// <param name="GainQuantity">盘盈合计。</param>
/// <param name="LossQuantity">盘亏合计。</param>
public sealed record StocktakePostResultDto(
    string PlanNo,
    int AdjustedLines,
    decimal GainQuantity,
    decimal LossQuantity);
