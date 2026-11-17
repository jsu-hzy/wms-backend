using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wms.Domain.Common;

namespace Wms.Infrastructure.Persistence.Interceptors;

/// <summary>
/// 审计字段拦截器：在 SaveChanges 之前统一填 CreatedAt/CreatedBy/UpdatedAt/UpdatedBy。
///
/// 为什么不让人在每个用例里手动赋值？
/// 41 张表、上百个写入点，只要有一处忘了，审计链就断了，而且断的地方往往就是出事的地方。
/// 把它放在 SaveChanges 这个唯一出口上，"忘记填"这件事在物理上不可能发生。
///
/// 为什么时间用本地时间而不是 UTC？
/// 数据库列默认值用的是 <c>SYSDATETIME()</c>（服务器本地时间）。
/// 应用层如果写 UTC，同一个字段就会出现两种时间基准，
/// 查询时的"今天"到底按哪个算就说不清了。一致性优先于"UTC 更正确"。
/// </summary>
public sealed class AuditSaveChangesInterceptor(ICurrentUserProvider currentUser) : SaveChangesInterceptor
{
    private readonly ICurrentUserProvider _currentUser = currentUser;

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ApplyAudit(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ApplyAudit(eventData.Context);
        return ValueTask.FromResult(result);
    }

    /// <summary>
    /// 只处理实现了 <see cref="IAuditable"/> 的实体。
    /// 新增填创建信息，修改只覆盖修改信息 —— 创建人永远不该被改掉。
    /// </summary>
    private void ApplyAudit(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = DateTime.Now;
        var operatorName = _currentUser.UserName;

        foreach (var entry in context.ChangeTracker.Entries<IAuditable>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.StampCreated(now, operatorName);
                    break;

                case EntityState.Modified:
                    entry.Entity.StampUpdated(now, operatorName);
                    break;
            }
        }
    }
}
