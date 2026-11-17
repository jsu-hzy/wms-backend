namespace Wms.Infrastructure.Persistence;

/// <summary>
/// 当前操作人来源。审计字段和作业记录都要用它。
///
/// 为什么在这里抽一层，而不是直接读 HttpContext？
/// 因为后台 Job、种子数据、单元测试都没有 HttpContext，
/// 但它们同样要写审计字段。抽成接口后，M3 加 JWT 时只要换一个实现，
/// 其余代码一行都不用改。
/// </summary>
public interface ICurrentUserProvider
{
    /// <summary>登录名。没有登录上下文时返回 "system"。</summary>
    string UserName { get; }
}
