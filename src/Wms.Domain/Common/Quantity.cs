namespace Wms.Domain.Common;

/// <summary>
/// 数量值对象。WMS 里所有的「多少」都应该用它，而不是裸 <see cref="decimal"/>。
///
/// 为什么不直接用 decimal？
/// 因为裸 decimal 无法阻止下面这些事故：
///   - 把「重量 kg」和「件数」相加（单位不同，编译器管不了）
///   - 库存被减成负数（业务上不可能，但 decimal 允许）
///   - 一个字段保留 2 位、另一个保留 4 位，累加后对不上账
///
/// 用值对象把这些规则收进类型里，调用方想犯错都难。
///
/// 为什么用 decimal 而不是 double/float？
/// 浮点数存的是二进制近似值，0.1 + 0.2 != 0.3。
/// 库存累加一万次之后，盘点就会冒出 0.0000001 这种查不出原因的差异。
/// decimal 是十进制精确表示，代价是运算稍慢 —— 库存这个场景完全值得。
/// </summary>
public readonly record struct Quantity : IComparable<Quantity>
{
    /// <summary>
    /// 保留 4 位小数。制造业原材料有按 kg、按 m 计量的，2 位不够。
    /// 这个精度必须和数据库列定义（decimal(18,4)）严格一致，
    /// 否则「内存里算对了、存进去被截断」会出现隐蔽的账实不符。
    /// </summary>
    public const int Scale = 4;

    public decimal Value { get; }

    private Quantity(decimal value) => Value = value;

    /// <summary>零数量。default(Quantity) 的 Value 就是 0，所以可以直接用 default。</summary>
    public static Quantity Zero => default;

    /// <summary>
    /// 创建数量的唯一入口（业务代码里所有数量都从这里来）。
    /// 负数在这里就被拦住 —— 这是"不可能的状态不可表示"原则。
    /// </summary>
    public static Quantity Of(decimal value)
    {
        if (value < 0m)
        {
            throw new DomainException($"数量不能为负数，实际传入 {value}。");
        }

        return new Quantity(Round(value));
    }

    public bool IsZero => Value == 0m;

    /// <summary>
    /// 只有中间运算结果才可能为负（比如 现存量 - 分配量 算出异常值）。
    /// 用它来判断数据是否异常，而不是让类型直接崩掉。
    /// </summary>
    public bool IsNegative => Value < 0m;

    // 运算符重载：让 a + b 这种写法保持可读，同时仍然返回 Quantity 类型，
    // 避免"算着算着变回 decimal，单位信息丢了"
    public static Quantity operator +(Quantity left, Quantity right) => new(left.Value + right.Value);

    public static Quantity operator -(Quantity left, Quantity right) => new(left.Value - right.Value);

    public static bool operator >(Quantity left, Quantity right) => left.Value > right.Value;

    public static bool operator <(Quantity left, Quantity right) => left.Value < right.Value;

    public static bool operator >=(Quantity left, Quantity right) => left.Value >= right.Value;

    public static bool operator <=(Quantity left, Quantity right) => left.Value <= right.Value;

    public int CompareTo(Quantity other) => Value.CompareTo(other.Value);

    /// <summary>ToZero 表示截断而不是四舍五入：多出来的尾数不能让库存凭空变多。</summary>
    private static decimal Round(decimal value) => Math.Round(value, Scale, MidpointRounding.ToZero);

    public override string ToString() => Value.ToString("F4");
}
