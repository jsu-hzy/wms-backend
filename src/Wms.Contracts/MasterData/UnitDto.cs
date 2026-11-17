namespace Wms.Contracts.MasterData;

/// <summary>
/// 计量单位的对外形状。
///
/// 为什么不直接把 <c>Wms.Domain.MasterData.Unit</c> 返回给前端？
/// 领域对象带审计字段、并发令牌、导航属性。直接返回等于把这些内部结构
/// 变成前端契约 —— 将来加一个字段就可能泄漏成本价、密码这类信息。
/// Contracts 这一层的作用就是：**"对外能看见什么"是可以审计的**。
/// </summary>
/// <param name="UnitCode">单位编码，如 KG。</param>
/// <param name="UnitName">单位名称。</param>
/// <param name="DecimalPlaces">该单位允许的小数位。</param>
/// <param name="IsActive">是否启用。</param>
public sealed record UnitDto(
    string UnitCode,
    string UnitName,
    byte DecimalPlaces,
    bool IsActive);
