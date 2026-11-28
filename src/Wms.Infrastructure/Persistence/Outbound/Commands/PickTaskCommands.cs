using Microsoft.EntityFrameworkCore;
using Wms.Application.Outbound;
using Wms.Domain.Common;
using Wms.Domain.Outbound;

namespace Wms.Infrastructure.Persistence.Outbound.Commands;

/// <summary>
/// 拣货作业实现。
///
/// 顺序原则：**先动库存、后改任务状态**。
/// 反过来（先提交任务再扣库存）一旦扣减失败，任务已经是"待发货"，
/// 而货还在货架上，发货环节会凭空少一批货，且没人知道是这一步出的问题。
/// 当前顺序最坏情况是"库存扣了、任务没提交"——同一批货被拣两次会被
/// 分配量校验挡住，属于可见故障。
/// </summary>
internal sealed class PickTaskCommands(
    OutboundDbContext db,
    IOutboundStockWriter stockWriter) : IPickTaskCommands
{
    private readonly OutboundDbContext _db = db;
    private readonly IOutboundStockWriter _stockWriter = stockWriter;

    public async Task ClaimAsync(long id, long operatorId, CancellationToken cancellationToken)
    {
        var task = await LoadAsync(id, cancellationToken);

        task.Claim(operatorId);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task StartPickingAsync(long id, CancellationToken cancellationToken)
    {
        var task = await LoadAsync(id, cancellationToken);

        task.StartPicking();
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task ScanAsync(long id, decimal quantity, string? labelCode, CancellationToken cancellationToken)
    {
        var task = await LoadAsync(id, cancellationToken);

        // 校验放在累加之前：扫错标签不能让已拣数量先加一次，
        // 否则重扫正确标签就会超额（数量已经脏了，状态却看不出来）
        if (!string.IsNullOrWhiteSpace(labelCode))
        {
            await _stockWriter.EnsureScannableAsync(
                task.MaterialId,
                task.ZoneId,
                labelCode,
                cancellationToken);
        }

        task.Scan(Quantity.Of(quantity));
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SubmitAsync(long id, CancellationToken cancellationToken)
    {
        var task = await LoadAsync(id, cancellationToken);

        // 先校验并推进状态（只在内存里），再动库存：
        // 反过来会出现"库存已扣、任务却因为状态不符提交失败"——货出了账没变
        task.Submit();

        await _stockWriter.IssueOutAsync(
            new IssueOutRequest(
                task.MaterialId,
                task.PickedQuantity.Value,
                task.RequisitionNo,
                // 必须带行号：不带就会按整张单匹配占用，
                // 多行单会拣 A 料扣 B 料的库存（R01）
                task.RequisitionOrderLineNo),
            cancellationToken);

        // 部分拣货：把这一行剩余的占用立刻放掉。
        // 不释放的话，没拣的那部分会永久锁着可用量，别人永远分配不到（T-C2-04）。
        var unconsumed = task.AllocatedQuantity.Value - task.PickedQuantity.Value;

        if (unconsumed > 0m && task.RequisitionOrderLineNo is int lineNo)
        {
            await _stockWriter.ReleaseLineAsync(task.RequisitionNo, lineNo, cancellationToken);
        }

        // 回写要料单进度：不写的话订单会永远停在「已分配」，
        // 计划员看不到"货已经拣出来了"，也就不会去安排发货。
        if (task.RequisitionOrderLineId is long lineId)
        {
            var order = await _db.RequisitionOrders
                .Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.RequisitionNo == task.RequisitionNo, cancellationToken);

            order?.RecordPicked(lineId, task.PickedQuantity);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<PickTask> LoadAsync(long id, CancellationToken cancellationToken) =>
        await _db.PickTasks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new DomainException($"拣货任务 {id} 不存在。");
}
