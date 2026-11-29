using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wms.Domain.Common;

namespace Wms.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Outbox 拦截器：把聚合根上的领域事件在同一个 SaveChanges 里写进 OutboxMessage。
///
/// 为什么不在领域方法里直接发消息？事务一旦回滚，消息已经发出去就收不回来。
/// 先落库、再由后台 Job 投递，才能保证"业务数据没有、事件也不会被消费"。
/// </summary>
public sealed class OutboxSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void Collect(DbContext? context)
    {
        if (context is null || context.Model.FindEntityType(typeof(OutboxMessage)) is null)
        {
            return;
        }

        var messages = new List<OutboxMessage>();

        foreach (var entry in context.ChangeTracker.Entries<AggregateRoot>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)
                || entry.Entity.DomainEvents.Count == 0)
            {
                continue;
            }

            foreach (var domainEvent in entry.Entity.DomainEvents)
            {
                messages.Add(OutboxMessage.Create(
                    eventType: domainEvent.GetType().FullName!,
                    payload: JsonSerializer.Serialize(domainEvent, domainEvent.GetType()),
                    occurredAt: domainEvent.OccurredAt.LocalDateTime));
            }

            entry.Entity.ClearDomainEvents();
        }

        if (messages.Count > 0)
        {
            context.Set<OutboxMessage>().AddRange(messages);
        }
    }
}
