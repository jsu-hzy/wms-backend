namespace Wms.Infrastructure.Persistence;

/// <summary>
/// 默认操作人实现：永远返回 "system"。
///
/// 使用场景：M3 之前的阶段、后台 Job、迁移与种子数据写入。
/// 与数据库列默认值 <c>N'system'</c> 保持一致，
/// 避免同一条记录在"代码写入"和"SQL 直接写入"两种路径下出现不同的人名。
///
/// 注意：这不是"匿名用户"。审计里出现 system 意味着"系统自动所为"，
/// 出问题时能立刻排除人为操作，这个区分对排查很重要。
/// </summary>
internal sealed class SystemUserProvider : ICurrentUserProvider
{
    public string UserName => "system";
}
