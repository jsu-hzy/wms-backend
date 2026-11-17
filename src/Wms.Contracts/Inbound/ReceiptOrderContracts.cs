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
public sealed record SubmitInspectionRequest(
    int LineNumber,
    decimal QualifiedQuantity,
    decimal UnqualifiedQuantity);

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
