using Microsoft.EntityFrameworkCore;
using Wms.Domain.Common;
using Wms.Infrastructure.Persistence.Inventory;

namespace Wms.Api.Outbox;

/// <summary>
/// Outbox 后台投递器：轮询待投递事件并标记状态。
///
/// 当前项目没有接消息中间件，所以"投递"落成结构化日志；
/// 以后换成 Kafka/RabbitMQ 时，只需替换这里的 PublishAsync，扫描与重试逻辑不变。
/// 失败重试 3 次后转为死信（Status=2），避免一条坏消息永久卡住队列。
/// </summary>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private const int BatchSize = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox 投递批次失败，下一轮重试");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }

    private async Task DispatchBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var pending = await db.OutboxMessages
            .Where(x => x.Status == OutboxMessageStatus.Pending)
            .OrderBy(x => x.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        if (pending.Count == 0)
        {
            return;
        }

        foreach (var message in pending)
        {
            try
            {
                await PublishAsync(message, cancellationToken);
                message.MarkProcessed(DateTime.Now);
            }
            catch (Exception ex)
            {
                message.MarkFailed(ex.Message, DateTime.Now);
                logger.LogWarning(ex, "Outbox 事件 {EventType} 投递失败（重试 {RetryCount}）",
                    message.EventType, message.RetryCount);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        // 没有真实 broker 时的投递落点：保留事件类型与发生时间，便于人工追溯/重放
        logger.LogInformation(
            "Outbox 投递 {EventType}（{OccurredAt:O}）：{Payload}",
            message.EventType,
            message.OccurredAt,
            message.Payload);

        return Task.CompletedTask;
    }
}
