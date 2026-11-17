namespace Wms.Contracts.MasterData;

/// <summary>
/// 往来单位对外形状。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="PartnerCode">编码。</param>
/// <param name="PartnerName">名称。</param>
/// <param name="PartnerType">角色（1 供应商 2 客户 3 两者）。</param>
/// <param name="ContactPerson">联系人。</param>
/// <param name="ContactPhone">联系电话。</param>
/// <param name="IsActive">是否启用。</param>
public sealed record PartnerDto(
    long Id,
    string PartnerCode,
    string PartnerName,
    byte PartnerType,
    string? ContactPerson,
    string? ContactPhone,
    bool IsActive);
