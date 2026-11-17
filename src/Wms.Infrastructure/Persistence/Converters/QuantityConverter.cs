using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Wms.Domain.Common;

namespace Wms.Infrastructure.Persistence.Converters;

/// <summary>
/// <see cref="Quantity"/> 与数据库 <c>decimal(18,4)</c> 之间的唯一转换点。
///
/// 为什么需要它：领域的数量是值对象，数据库只有 decimal。
/// 如果没有一个集中的转换点，每处映射都要自己写 <c>q.Value</c>，
/// 早晚出现某处漏了转换、把 8 字节结构体硬塞进 decimal 列的事故。
///
/// 从数据库读回时走 <see cref="Quantity.Of"/>，负数会直接抛异常 ——
/// 这是有意的：数量为负说明数据被写坏了，应该立刻炸出来，
/// 而不是悄悄读成一个"负数数量"继续参与计算。
/// </summary>
public static class QuantityConverter
{
    /// <summary>
    /// 精度必须与 <see cref="Quantity.Scale"/> 及数据库列 <c>decimal(18,4)</c> 三者一致。
    /// 改这里就要同时改另外两处，否则会出现"内存里对、存进去被截断"。
    /// </summary>
    public const int Precision = 18;

    /// <summary>小数位数。</summary>
    public const int Scale = Quantity.Scale;

    /// <summary>可复用的转换器实例（EF Core 要求同一模型内复用同一实例）。</summary>
    public static readonly ValueConverter<Quantity, decimal> Instance = new(
        quantity => quantity.Value,
        value => Quantity.Of(value));
}
