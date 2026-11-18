namespace Wms.Contracts.Outbound;

/// <summary>要料明细行请求。</summary>
/// <param name="MaterialId">物料。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="RequestedQuantity">申请数量。</param>
/// <param name="Remark">备注。</param>
public sealed record RequisitionLineRequest(
    long MaterialId,
    string UnitCode,
    decimal RequestedQuantity,
    string? Remark = null);

/// <summary>
/// 新建要料单请求。
/// 行号由服务端生成：(单据, 行号) 是唯一键，让前端定行号迟早会撞。
/// </summary>
/// <param name="RequisitionNo">要料单号。</param>
/// <param name="WarehouseId">发货仓库。</param>
/// <param name="RequesterDept">需求部门。</param>
/// <param name="RequesterName">申请人。</param>
/// <param name="RequiredDate">需求日期。</param>
/// <param name="Priority">1 紧急 2 普通 3 低。</param>
/// <param name="Remark">备注。</param>
/// <param name="Lines">明细行。</param>
public sealed record CreateRequisitionRequest(
    string RequisitionNo,
    long WarehouseId,
    string? RequesterDept = null,
    string? RequesterName = null,
    DateOnly? RequiredDate = null,
    byte Priority = 2,
    string? Remark = null,
    IReadOnlyList<RequisitionLineRequest>? Lines = null);

/// <summary>要料单对外形状。</summary>
/// <param name="Id">主键。</param>
/// <param name="RequisitionNo">单号。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="Status">状态。</param>
/// <param name="Priority">优先级。</param>
/// <param name="TotalRequestedQuantity">申请合计。</param>
/// <param name="Lines">明细。</param>
public sealed record RequisitionDto(
    long Id,
    string RequisitionNo,
    long WarehouseId,
    byte Status,
    byte Priority,
    decimal TotalRequestedQuantity,
    IReadOnlyList<RequisitionLineDto> Lines);

/// <summary>拣货任务对外形状。</summary>
/// <param name="Id">主键。</param>
/// <param name="TaskNo">任务号。</param>
/// <param name="RequisitionNo">来源要料单号。</param>
/// <param name="ZoneId">负责库区。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="RequiredQuantity">需求数量。</param>
/// <param name="AllocatedQuantity">已分配数量。</param>
/// <param name="PickedQuantity">已拣数量。</param>
/// <param name="Status">状态（1 待领取 2 待拣货 3 拣货中 4 待发货 5 已取消）。</param>
/// <param name="OperatorId">领取人。</param>
public sealed record PickTaskDto(
    long Id,
    string TaskNo,
    string RequisitionNo,
    long ZoneId,
    long MaterialId,
    string UnitCode,
    decimal RequiredQuantity,
    decimal AllocatedQuantity,
    decimal PickedQuantity,
    byte Status,
    long? OperatorId);

/// <summary>要料行对外形状。</summary>
/// <param name="LineNumber">行号。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="RequestedQuantity">申请数量。</param>
/// <param name="AllocatedQuantity">已分配数量。</param>
/// <param name="Status">行状态。</param>
public sealed record RequisitionLineDto(
    int LineNumber,
    long MaterialId,
    string UnitCode,
    decimal RequestedQuantity,
    decimal AllocatedQuantity,
    byte Status);
