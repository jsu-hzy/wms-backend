namespace Wms.Contracts.MasterData;

/// <summary>
/// 新建物料的请求。
///
/// 为什么编码在这里、而修改请求里没有编码？
/// 编码是业务唯一标识，建了就不能改（改了等于换物料，历史单据会对不上）。
/// 用"请求类型里干脆没有这个字段"来表达这条约束，比在文档里写一句提醒可靠得多 ——
/// 前端想传都没有位置传。
/// </summary>
/// <param name="MaterialCode">物料编码，不超过 32 字符。</param>
/// <param name="MaterialName">物料名称，不超过 100 字符。</param>
/// <param name="BaseUnitCode">基本单位编码，必须已存在。</param>
/// <param name="IsBatchManaged">是否按批次管理。</param>
/// <param name="IsShelfLifeManaged">是否按效期管理（为 true 时必须同时开批次）。</param>
/// <param name="IsInspectionExempt">是否免检。</param>
/// <param name="SafetyStock">安全库存，不能为负。</param>
/// <param name="Specification">规格型号。</param>
/// <param name="CategoryCode">分类编码。</param>
/// <param name="Remark">备注。</param>
public sealed record CreateMaterialRequest(
    string MaterialCode,
    string MaterialName,
    string BaseUnitCode,
    bool IsBatchManaged,
    bool IsShelfLifeManaged,
    bool IsInspectionExempt,
    decimal SafetyStock,
    string? Specification = null,
    string? CategoryCode = null,
    string? Remark = null);

/// <summary>
/// 修改物料的请求。同样不含编码，也不含批次/效期开关 ——
/// 那两个开关一旦有库存就不能改（见 <c>Material.Update</c> 的说明）。
/// </summary>
/// <param name="MaterialName">物料名称。</param>
/// <param name="IsInspectionExempt">是否免检。</param>
/// <param name="SafetyStock">安全库存。</param>
/// <param name="Specification">规格型号。</param>
/// <param name="CategoryCode">分类编码。</param>
/// <param name="Remark">备注。</param>
public sealed record UpdateMaterialRequest(
    string MaterialName,
    bool IsInspectionExempt,
    decimal SafetyStock,
    string? Specification = null,
    string? CategoryCode = null,
    string? Remark = null);
