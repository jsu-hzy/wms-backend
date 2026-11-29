namespace Wms.Contracts.Inbound;

/// <summary>收货行请求（建单时带的行）。</summary>
/// <param name="MaterialId">物料 Id。</param>
/// <param name="UnitCode">单位编码。</param>
/// <param name="ExpectedQuantity">应收数量。</param>
/// <param name="Remark">备注。</param>
public sealed record ReceiptLineRequest(
    long MaterialId,
    string UnitCode,
    decimal ExpectedQuantity,
    string? Remark = null);

/// <summary>
/// 新建收货单请求。
/// 行号由服务端按顺序生成，不接受前端传 —— 让前端定行号，
/// 重复或跳号迟早会出现，而 (单据, 行号) 是唯一键。
/// </summary>
/// <param name="ReceiptNo">收货单号（由单号规则生成后传入，或留空由服务端生成）。</param>
/// <param name="WarehouseId">收货仓库。</param>
/// <param name="SourceType">1 采购 2 生产 3 退货。</param>
/// <param name="SupplierId">供应商（采购收货必填）。</param>
/// <param name="SourceNo">上游单号。</param>
/// <param name="ExpectedArrivalDate">预计到货日期。</param>
/// <param name="Remark">备注。</param>
/// <param name="Lines">明细行。</param>
public sealed record CreateReceiptOrderRequest(
    string ReceiptNo,
    long WarehouseId,
    byte SourceType,
    long? SupplierId = null,
    string? SourceNo = null,
    DateOnly? ExpectedArrivalDate = null,
    string? Remark = null,
    IReadOnlyList<ReceiptLineRequest>? Lines = null);

/// <summary>点收请求。</summary>
/// <param name="LineNumber">行号。</param>
/// <param name="ReceivedQuantity">实收数量。</param>
/// <param name="RejectedQuantity">当场拒收数量。</param>
/// <param name="BatchNo">批次号。</param>
/// <param name="ProductionDate">生产日期。</param>
/// <param name="ExpiryDate">有效期。</param>
public sealed record ReceiveLineRequest(
    int LineNumber,
    decimal ReceivedQuantity,
    decimal RejectedQuantity = 0m,
    string? BatchNo = null,
    DateOnly? ProductionDate = null,
    DateOnly? ExpiryDate = null);

/// <summary>质检结果请求。</summary>
/// <param name="LineNumber">行号。</param>
/// <param name="QualifiedQuantity">合格数量。</param>
/// <param name="UnqualifiedQuantity">不合格数量。</param>
/// <param name="RejectReason">拒收原因；不填时默认「IQC 判定不合格」，会写进自动生成的拒收单。</param>
/// <param name="Remark">备注（不合格描述），写入质检单。</param>
public sealed record SubmitInspectionRequest(
    int LineNumber,
    decimal QualifiedQuantity,
    decimal UnqualifiedQuantity,
    string? RejectReason = null,
    string? Remark = null);

/// <summary>收货单对外形状。</summary>
/// <param name="Id">主键。</param>
/// <param name="ReceiptNo">单号。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="SupplierId">供应商。</param>
/// <param name="SourceType">来源类型。</param>
/// <param name="Status">单据状态（1 待收 2 已收 3 质检中 4 已完成 5 已取消）。</param>
/// <param name="TotalExpectedQty">应收合计。</param>
/// <param name="ActualArrivalAt">实际到货时间。</param>
/// <param name="Lines">明细。</param>
public sealed record ReceiptOrderDto(
    long Id,
    string ReceiptNo,
    long WarehouseId,
    long? SupplierId,
    byte SourceType,
    byte Status,
    decimal TotalExpectedQty,
    DateTime? ActualArrivalAt,
    IReadOnlyList<ReceiptOrderLineDto> Lines);

/// <summary>收货行对外形状。</summary>
/// <param name="LineNumber">行号。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="ExpectedQuantity">应收。</param>
/// <param name="ReceivedQuantity">实收。</param>
/// <param name="RejectedQuantity">拒收。</param>
/// <param name="BatchNo">批次号。</param>
/// <param name="ExpiryDate">有效期。</param>
/// <param name="Status">行状态（1 待收 2 已收 3 质检中 4 合格 5 不合格 6 已上架）。</param>
public sealed record ReceiptOrderLineDto(
    int LineNumber,
    long MaterialId,
    string UnitCode,
    decimal ExpectedQuantity,
    decimal ReceivedQuantity,
    decimal RejectedQuantity,
    string? BatchNo,
    DateOnly? ExpiryDate,
    byte Status);

/// <summary>
/// 质检提交结果。
///
/// 为什么从 204 改成 200 带摘要？因为「合格多少、不合格多少、生成了哪张拒收单」
/// 是操作员必须当场看到的信息 —— 只回 204，他得自己再翻三个页面才能确认。
/// </summary>
/// <param name="InspectionNo">质检单号。</param>
/// <param name="InspectedQuantity">检验数量（= 待检量）。</param>
/// <param name="QualifiedQuantity">合格数量。</param>
/// <param name="UnqualifiedQuantity">不合格数量。</param>
/// <param name="Result">判定结果（2 合格 / 3 不合格 / 4 让步接收）。</param>
/// <param name="RejectNo">自动生成的拒收单号；全部合格时为空。</param>
public sealed record InspectionResultDto(
    string InspectionNo,
    decimal InspectedQuantity,
    decimal QualifiedQuantity,
    decimal UnqualifiedQuantity,
    byte Result,
    string? RejectNo);

/// <summary>质检单查询形状。</summary>
public sealed record InspectionDto(
    long Id,
    string InspectionNo,
    long ReceiptOrderLineId,
    decimal InspectedQuantity,
    decimal QualifiedQuantity,
    decimal UnqualifiedQuantity,
    byte Result,
    DateTime? InspectedAt);

/// <summary>拒收单查询形状。</summary>
public sealed record RejectOrderDto(
    long Id,
    string RejectNo,
    long ReceiptOrderId,
    long ReceiptOrderLineId,
    long MaterialId,
    string UnitCode,
    decimal RejectQuantity,
    string RejectReason,
    byte Status,
    DateTime? HandledAt);

/// <summary>
/// 处置拒收单。
/// <param name="Target">2 已退回供应商 / 3 已报废。</param>
/// </summary>
public sealed record HandleRejectRequest(byte Target);

/// <summary>
/// 上架结果摘要：让调用方不必再查上架任务表才知道这次搬了什么。
/// </summary>
/// <param name="TaskNo">上架任务号。</param>
/// <param name="FromLocationId">实际移出的货位。</param>
/// <param name="ToLocationId">实际移入的货位。</param>
/// <param name="Quantity">本次上架数量。</param>
public sealed record PutawayResultDto(
    string TaskNo,
    long FromLocationId,
    long ToLocationId,
    decimal Quantity);

/// <summary>让步接收审批请求。</summary>
/// <param name="Remark">审批理由（写入质检单备注）。</param>
public sealed record ConcessionRequest(string? Remark);

/// <summary>让步接收结果。</summary>
/// <param name="RejectNo">被放行的拒收单号。</param>
/// <param name="InspectionNo">对应质检单号。</param>
/// <param name="ApprovedBy">审批人登录名。</param>
/// <param name="Quantity">回补可用的数量。</param>
public sealed record ConcessionResultDto(
    string RejectNo,
    string InspectionNo,
    string ApprovedBy,
    decimal Quantity);
