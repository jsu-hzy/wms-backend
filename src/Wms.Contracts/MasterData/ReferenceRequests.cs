namespace Wms.Contracts.MasterData;

/// <summary>新建单位请求。编码建好后不可改，所以修改请求里没有它。</summary>
/// <param name="UnitCode">单位编码，如 KG。</param>
/// <param name="UnitName">单位名称。</param>
/// <param name="DecimalPlaces">小数位，0~4。</param>
public sealed record CreateUnitRequest(
    string UnitCode,
    string UnitName,
    byte DecimalPlaces);

/// <summary>修改单位请求。</summary>
/// <param name="UnitName">单位名称。</param>
/// <param name="DecimalPlaces">小数位，0~4。</param>
public sealed record UpdateUnitRequest(
    string UnitName,
    byte DecimalPlaces);

/// <summary>新建往来单位请求。</summary>
/// <param name="PartnerCode">编码。</param>
/// <param name="PartnerName">名称。</param>
/// <param name="PartnerType">1 供应商 / 2 客户 / 3 两者。</param>
/// <param name="ContactPerson">联系人。</param>
/// <param name="ContactPhone">联系电话。</param>
/// <param name="Address">地址。</param>
public sealed record CreatePartnerRequest(
    string PartnerCode,
    string PartnerName,
    byte PartnerType,
    string? ContactPerson = null,
    string? ContactPhone = null,
    string? Address = null);

/// <summary>修改往来单位请求。</summary>
/// <param name="PartnerName">名称。</param>
/// <param name="PartnerType">1 供应商 / 2 客户 / 3 两者。</param>
/// <param name="ContactPerson">联系人。</param>
/// <param name="ContactPhone">联系电话。</param>
/// <param name="Address">地址。</param>
public sealed record UpdatePartnerRequest(
    string PartnerName,
    byte PartnerType,
    string? ContactPerson = null,
    string? ContactPhone = null,
    string? Address = null);
