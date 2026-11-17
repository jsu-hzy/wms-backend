namespace Wms.Contracts.MasterData;

/// <summary>
/// 单位换算规则的对外形状。
/// 带上 <see cref="MaterialCode"/> 是给界面用的：列表里只显示 Id 没人看得懂，
/// 让后端 join 一次，比让前端逐个反查物料省事得多。
/// </summary>
/// <param name="Id">主键。</param>
/// <param name="MaterialId">物料 Id。</param>
/// <param name="MaterialCode">物料编码。</param>
/// <param name="FromUnitCode">源单位。</param>
/// <param name="ToUnitCode">目标单位。</param>
/// <param name="Factor">1 个源单位 = Factor 个目标单位。</param>
public sealed record UnitConversionDto(
    long Id,
    long MaterialId,
    string MaterialCode,
    string FromUnitCode,
    string ToUnitCode,
    decimal Factor);

/// <summary>新建换算规则请求。</summary>
/// <param name="MaterialId">物料 Id。</param>
/// <param name="FromUnitCode">源单位。</param>
/// <param name="ToUnitCode">目标单位。</param>
/// <param name="Factor">换算率，最多 6 位小数。</param>
public sealed record CreateUnitConversionRequest(
    long MaterialId,
    string FromUnitCode,
    string ToUnitCode,
    decimal Factor);

/// <summary>修改换算率请求（物料与单位对不可改）。</summary>
/// <param name="Factor">换算率。</param>
public sealed record UpdateUnitConversionRequest(decimal Factor);
