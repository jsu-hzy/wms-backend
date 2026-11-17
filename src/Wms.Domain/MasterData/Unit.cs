namespace Wms.Domain.MasterData;

/// <summary>
/// 计量单位（kg / pcs / m …）。
///
/// 为什么它不继承 <see cref="Common.AuditedEntity"/>？
/// 因为它的主键是业务编码 <see cref="UnitCode"/>（nvarchar），不是自增 Id。
/// 硬塞进自增主键基类会多出一个数据库里并不存在的 Id 列，
/// 而且基类的 Equals 靠 Id 比较 —— Id 恒为 0 时所有单位会被判成同一个东西。
/// 所以这里单独实现 <see cref="Common.IAuditable"/>，审计字段就地声明。
///
/// 为什么单位要有 <see cref="DecimalPlaces"/>？
/// 件数只能整件（0 位），重量能到克（4 位）。同一个系统里不同单位精度不同，
/// 全靠前端"记得保留几位"一定会出错，把精度定义在数据里才是可靠做法。
/// </summary>
public sealed class Unit : Common.IAuditable
{
    /// <summary>单位编码，如 KG / PCS / M。业务主键。</summary>
    public string UnitCode { get; private set; } = string.Empty;

    /// <summary>单位名称，如 千克。</summary>
    public string UnitName { get; private set; } = string.Empty;

    /// <summary>该单位允许的小数位（件数=0，重量=4）。</summary>
    public byte DecimalPlaces { get; private set; } = 4;

    /// <summary>是否启用。停用而不是删除，历史单据还要靠它显示单位名。</summary>
    public bool IsActive { get; private set; } = true;

    public DateTime CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = "system";

    public DateTime? UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>
    /// 新建单位。编码即主键，建好后不可修改（改编码等于换了一个单位，
    /// 物料的外键会指向一个不存在的东西）。
    /// </summary>
    public static Unit Create(string unitCode, string unitName, byte decimalPlaces)
    {
        EnsureCode(unitCode);
        EnsureName(unitName);
        EnsureDecimalPlaces(decimalPlaces);

        return new Unit
        {
            UnitCode = unitCode.Trim(),
            UnitName = unitName.Trim(),
            DecimalPlaces = decimalPlaces,
            IsActive = true
        };
    }

    /// <summary>
    /// 修改名称与精度。
    ///
    /// 为什么精度要限制在 0~4？
    /// 因为库存数量的值对象 <see cref="Common.Quantity"/> 固定保留 4 位小数。
    /// 允许写 6 位，用户填的数据会在换算时被悄悄截断，
    /// 到盘点是"总差一点"却查不出原因 —— 宁可在这里拒绝。
    /// </summary>
    public void Update(string unitName, byte decimalPlaces)
    {
        EnsureName(unitName);
        EnsureDecimalPlaces(decimalPlaces);

        UnitName = unitName.Trim();
        DecimalPlaces = decimalPlaces;
    }

    /// <summary>停用。历史单据仍要显示单位名称，所以不删除。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>重新启用。</summary>
    public void Activate() => IsActive = true;

    private static void EnsureCode(string unitCode)
    {
        if (string.IsNullOrWhiteSpace(unitCode))
        {
            throw new Common.DomainException("单位编码不能为空。");
        }

        if (unitCode.Trim().Length > 16)
        {
            throw new Common.DomainException($"单位编码不能超过 16 个字符，当前 {unitCode.Trim().Length}。");
        }
    }

    private static void EnsureName(string unitName)
    {
        if (string.IsNullOrWhiteSpace(unitName))
        {
            throw new Common.DomainException("单位名称不能为空。");
        }

        if (unitName.Trim().Length > 32)
        {
            throw new Common.DomainException($"单位名称不能超过 32 个字符，当前 {unitName.Trim().Length}。");
        }
    }

    private static void EnsureDecimalPlaces(byte decimalPlaces)
    {
        if (decimalPlaces > Common.Quantity.Scale)
        {
            throw new Common.DomainException(
                $"单位小数位不能超过 {Common.Quantity.Scale} 位（数量值对象只保留 4 位），当前 {decimalPlaces}。");
        }
    }

    void Common.IAuditable.StampCreated(DateTime occurredAt, string @operator)
    {
        CreatedAt = occurredAt;
        CreatedBy = @operator;
    }

    void Common.IAuditable.StampUpdated(DateTime occurredAt, string @operator)
    {
        UpdatedAt = occurredAt;
        UpdatedBy = @operator;
    }
}
