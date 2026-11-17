namespace Wms.Contracts.MasterData;

/// <summary>
/// 物料列表项。列表接口只返回"一眼要看到"的字段。
///
/// 为什么列表和详情要分成两个 record，而不是共用一个"全字段"DTO？
/// 列表一次可能返回 500 条，把规格型号、备注、审计字段全带上，
/// 序列化开销和网络传输都翻好几倍，而列表页根本不显示它们。
/// 按用途裁剪字段，是成本最低的性能优化。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="MaterialCode">物料编码。</param>
/// <param name="MaterialName">物料名称。</param>
/// <param name="BaseUnitCode">基本单位编码。</param>
/// <param name="IsBatchManaged">是否按批次管理。</param>
/// <param name="IsShelfLifeManaged">是否按效期管理。</param>
/// <param name="IsInspectionExempt">是否免检。</param>
/// <param name="IsActive">是否启用。</param>
public sealed record MaterialListItem(
    long Id,
    string MaterialCode,
    string MaterialName,
    string BaseUnitCode,
    bool IsBatchManaged,
    bool IsShelfLifeManaged,
    bool IsInspectionExempt,
    bool IsActive);

/// <summary>
/// 物料详情。比列表多出规格、分类、安全库存、备注。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="MaterialCode">物料编码。</param>
/// <param name="MaterialName">物料名称。</param>
/// <param name="Specification">规格型号。</param>
/// <param name="CategoryCode">物料分类编码。</param>
/// <param name="BaseUnitCode">基本单位编码。</param>
/// <param name="IsBatchManaged">是否按批次管理。</param>
/// <param name="IsShelfLifeManaged">是否按效期管理。</param>
/// <param name="IsInspectionExempt">是否免检。</param>
/// <param name="SafetyStock">安全库存。用 decimal 而不是 Quantity，
/// 因为 Quantity 是领域类型，Contracts 不应该依赖领域层。</param>
/// <param name="IsActive">是否启用。</param>
/// <param name="Remark">备注。</param>
public sealed record MaterialDetail(
    long Id,
    string MaterialCode,
    string MaterialName,
    string? Specification,
    string? CategoryCode,
    string BaseUnitCode,
    bool IsBatchManaged,
    bool IsShelfLifeManaged,
    bool IsInspectionExempt,
    decimal SafetyStock,
    bool IsActive,
    string? Remark);
