namespace Wms.Domain.Common;

/// <summary>
/// 审计字段契约：谁在什么时候创建的、谁在什么时候改的。
///
/// 为什么领域层要定义这个接口？
/// 因为写入审计字段的实现（EF Core 拦截器）在基础设施层，
/// 而领域层不能反过来依赖基础设施层。所以由领域层定"需要什么"，
/// 基础设施层去实现"怎么填" —— 依赖方向仍然是向内的。
///
/// 为什么用方法而不是 public setter？
/// 审计字段一旦能被任意代码赋值，"谁改的"就失去了证据价值。
/// 只有拦截器（唯一合法调用方）能改，才叫审计。
/// </summary>
public interface IAuditable
{
    /// <summary>创建时间（写入后不再变）。</summary>
    DateTime CreatedAt { get; }

    /// <summary>创建人（登录名，没有登录上下文时用 system）。</summary>
    string CreatedBy { get; }

    /// <summary>最后修改时间；从未改过为 null，而不是给个默认值。</summary>
    DateTime? UpdatedAt { get; }

    /// <summary>最后修改人。</summary>
    string? UpdatedBy { get; }

    /// <summary>新增时由拦截器调用，一次性写死创建信息。</summary>
    void StampCreated(DateTime occurredAt, string @operator);

    /// <summary>修改时由拦截器调用，只覆盖修改信息，不动创建信息。</summary>
    void StampUpdated(DateTime occurredAt, string @operator);
}
