using Wms.Application.Inventory;

namespace Wms.Api.Maintenance;

/// <summary>
/// 每日维护调度器。
///
/// 只负责"什么时候跑"，不承载对账/快照逻辑；真正的逻辑在
/// <see cref="IDailyMaintenance.RunOnceAsync"/>，测试可以直接调它，不必等时钟。
///
/// RunAtHour 的语义是"不早于该点"：服务器 2 点关机、10 点起来时，
/// 第一轮 tick 发现已过点且今天没跑过，就会补跑一次 —— 这是有意为之。
/// </summary>
public sealed class DailyMaintenanceWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<DailyMaintenanceWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var runAtHour = Math.Clamp(configuration.GetValue("Maintenance:RunAtHour", 2), 0, 23);
        DateOnly? lastRunDate = null;

        using var timer = new PeriodicTimer(Interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.Now;
                var today = DateOnly.FromDateTime(now);

                if (now.Hour >= runAtHour && lastRunDate != today)
                {
                    using var scope = scopeFactory.CreateScope();
                    var maintenance = scope.ServiceProvider.GetRequiredService<IDailyMaintenance>();

                    await maintenance.RunOnceAsync(today, stoppingToken);
                    lastRunDate = today;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // 单轮失败不能把宿主带崩：明天/下一轮还会再试。
                logger.LogError(ex, "每日维护任务执行失败");
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
