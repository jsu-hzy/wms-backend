namespace Wms.Application.Common;

/// <summary>
/// 写动作幂等存储：用 (Action, SourceNo, SourceLineNo) 定位一次写操作的结果。
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>同键已处理过则返回第一次的结果；没有则返回 null。</summary>
    Task<T?> TryGetAsync<T>(
        string action,
        string sourceNo,
        int? sourceLineNo,
        CancellationToken cancellationToken)
        where T : class;

    /// <summary>
    /// 登记本次结果；只加到当前上下文，由调用方在同一事务内 SaveChanges。
    /// </summary>
    void Record(string action, string sourceNo, int? sourceLineNo, object result);
}
