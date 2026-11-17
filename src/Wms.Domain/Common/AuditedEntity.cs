namespace Wms.Domain.Common;

/// <summary>
/// 带审计字段与乐观锁的实体基类（自增主键 <see cref="long"/> 的那一类）。
///
/// 为什么审计字段不放在 <see cref="Entity"/> 里？
/// Entity 要能描述"任何有标识的对象"，包括那些没有审计需求的中间对象；
/// 把审计塞进最底层基类，等于强迫所有实体都背四个可能用不到的字段。
///
/// 为什么 <see cref="RowVersion"/> 是 <c>byte[]</c>？
/// SQL Server 的 <c>rowversion</c> 就是 8 字节二进制，改成 long 或字符串都要多一层无意义转换。
/// EF Core 通过 <c>IsRowVersion()</c> 把它当并发令牌：
/// UPDATE 时自动带上 <c>WHERE RowVersion = @旧值</c>，影响 0 行就抛并发异常。
/// 这是防超卖的数据库层防线（业务层校验是第一层）。
/// </summary>
public abstract class AuditedEntity : Entity, IAuditable
{
    /// <summary>创建时间。由拦截器在 SaveChanges 前写入，业务代码不碰。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>创建人。默认 system，表示"不是某个登录用户触发的"（迁移、种子数据、后台 Job）。</summary>
    public string CreatedBy { get; private set; } = "system";

    /// <summary>最后修改时间。null 表示从未修改过，比"等于创建时间"更能表达事实。</summary>
    public DateTime? UpdatedAt { get; private set; }

    /// <summary>最后修改人。</summary>
    public string? UpdatedBy { get; private set; }

    /// <summary>并发令牌。数据库生成，应用层只读。</summary>
    public byte[] RowVersion { get; private set; } = [];

    // 显式接口实现：业务代码手里有具体实体时看不到这两个方法，
    // 也就不会有人"顺手"改一下 CreatedAt。
    void IAuditable.StampCreated(DateTime occurredAt, string @operator)
    {
        CreatedAt = occurredAt;
        CreatedBy = @operator;
    }

    void IAuditable.StampUpdated(DateTime occurredAt, string @operator)
    {
        UpdatedAt = occurredAt;
        UpdatedBy = @operator;
    }
}
