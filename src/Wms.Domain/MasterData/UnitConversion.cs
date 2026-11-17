using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 单位换算规则：1 个 <see cref="FromUnitCode"/> = <see cref="Factor"/> 个 <see cref="ToUnitCode"/>。
/// 例：1 托 = 50 包 → From=PLT, To=PKG, Factor=50。
///
/// 为什么换算率绑在物料上而不是单位对上？
/// 因为"1 托盘等于多少包"取决于这个物料一包多大 —— 同一个 PLT→PKG，
/// A 物料可能是 50，B 物料可能是 20。挂在单位对上是错的。
///
/// 为什么 Factor 用 decimal(18,6) 而不是 double？
/// 换算率经常带小数（1 箱 = 12.5 kg）。浮点会让换算结果出现尾差，
/// 一万次换算后库存就对不上账了。这里放宽到 6 位小数，
/// 是因为换算率比库存数量需要更高精度（1/3 这类除不尽的情况）。
/// </summary>
public sealed class UnitConversion : AuditedEntity
{
    /// <summary>被换算的物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>源单位（数量为 1 的那个单位）。</summary>
    public string FromUnitCode { get; private set; } = string.Empty;

    /// <summary>目标单位。</summary>
    public string ToUnitCode { get; private set; } = string.Empty;

    /// <summary>换算率：1 个源单位 = Factor 个目标单位。必须大于 0（数据库有 CHECK 兜底）。</summary>
    public decimal Factor { get; private set; }

    /// <summary>导航属性：所属物料。由 EF Core 按 MaterialId 关联填充。</summary>
    public Material? Material { get; private set; }

    /// <summary>
    /// 新建换算规则。
    ///
    /// 三条规则都在这里拦：
    /// 1. 换算率必须大于 0 —— 0 或负数的换算率会让"1 托 = 0 包"这种荒谬结果进入库存计算；
    /// 2. 源单位和目标单位不能相同 —— 同单位换算恒等于 1，纯属脏数据；
    /// 3. 换算率最多 6 位小数 —— 与数据库 decimal(18,6) 对齐，多出来会被静默截断，
    ///    累积到几万次换算后就是一笔对不上的账。
    /// </summary>
    public static UnitConversion Create(
        long materialId,
        string fromUnitCode,
        string toUnitCode,
        decimal factor)
    {
        if (materialId <= 0)
        {
            throw new DomainException("换算规则必须挂在某个物料上。");
        }

        var from = EnsureUnitCode(fromUnitCode, "源单位");
        var to = EnsureUnitCode(toUnitCode, "目标单位");

        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException($"源单位与目标单位相同（{from}），同单位换算规则没有意义。");
        }

        EnsureFactor(factor);

        return new UnitConversion
        {
            MaterialId = materialId,
            FromUnitCode = from,
            ToUnitCode = to,
            Factor = factor
        };
    }

    /// <summary>
    /// 只需要改换算率，不需要重建规则：物料与单位对是这条规则的身份。
    /// </summary>
    public void UpdateFactor(decimal factor)
    {
        EnsureFactor(factor);
        Factor = factor;
    }

    private static string EnsureUnitCode(string unitCode, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new DomainException($"{fieldName}不能为空。");
        }

        if (unitCode.Trim().Length > 16)
        {
            throw new DomainException($"{fieldName}编码不能超过 16 个字符，当前 {unitCode.Trim().Length}。");
        }

        return unitCode.Trim();
    }

    private static void EnsureFactor(decimal factor)
    {
        if (factor <= 0m)
        {
            throw new DomainException($"换算率必须大于 0，当前 {factor}。");
        }

        // 6 位是数据库 decimal(18,6) 的精度；再多会被截断而不报错
        if (decimal.Round(factor, 6) != factor)
        {
            throw new DomainException($"换算率最多保留 6 位小数，当前 {factor}。");
        }
    }
}
