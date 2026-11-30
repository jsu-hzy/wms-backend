using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wms.Application.Outbound;
using Wms.Domain.Common;
using Wms.Domain.Outbound;
using Wms.Infrastructure.Persistence.MasterData;
using Wms.Infrastructure.Persistence.Transactions;

namespace Wms.Infrastructure.Persistence.Outbound.Commands;

/// <summary>
/// 拣货作业实现。
///
/// 提交动作的四件事（任务状态、库存扣减、剩余占用释放、要料单回写）
/// 现在在**同一个事务**里：任何一步失败都整体回滚。
///
/// 改造前的顺序是"先扣库存（独立事务），再改任务状态"：
/// 一旦第二步失败，库存已经扣了、任务仍是拣货中，重试会把同一批货再扣一次。
/// 这类错误只在并发或异常路径出现，正常点一次永远看不到。
/// </summary>
internal sealed class PickTaskCommands(
    OutboundDbContext db,
    MasterDataDbContext masterData,
    IOutboundStockWriter stockWriter,
    ITransactionCoordinator transactions,
    ILogger<PickTaskCommands> logger) : IPickTaskCommands
{
    private readonly OutboundDbContext _db = db;
    private readonly MasterDataDbContext _masterData = masterData;
    private readonly IOutboundStockWriter _stockWriter = stockWriter;
    private readonly ILogger<PickTaskCommands> _logger = logger;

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

    public async Task ScanAsync(
        long id,
        decimal quantity,
        string? labelCode,
        long? operatorId,
        CancellationToken cancellationToken)
    {
        var task = await LoadAsync(id, cancellationToken);
        var result = PickTaskScanResult.Success;
        string? failReason = null;

        // 校验放在累加之前：扫错标签不能让已拣数量先加一次，
        // 否则重扫正确标签就会超额（数量已经脏了，状态却看不出来）。
        // 但校验失败也要落一条 PickTaskScan —— "扫了没反应"必须有据可查。
        if (!string.IsNullOrWhiteSpace(labelCode))
        {
            try
            {
                await _stockWriter.EnsureScannableAsync(
                    task.MaterialId,
                    task.ZoneId,
                    labelCode,
                    cancellationToken);
            }
            catch (DomainException ex)
            {
                result = PickTaskScanResult.Failed;
                failReason = ex.Message;
            }
        }

        if (result == PickTaskScanResult.Success)
        {
            task.Scan(Quantity.Of(quantity));
        }

        _db.PickTaskScans.Add(PickTaskScan.Create(
            pickTaskId: task.Id,
            labelId: null,
            labelCode: labelCode,
            locationId: null,
            scannedQuantity: quantity,
            scanResult: result,
            failReason: failReason,
            operatorId: operatorId,
            scannedAt: DateTime.Now));

        await _db.SaveChangesAsync(cancellationToken);

        if (result == PickTaskScanResult.Failed)
        {
            throw new DomainException(failReason!);
        }
    }

    public async Task SubmitAsync(long id, CancellationToken cancellationToken)
    {
        var task = await LoadAsync(id, cancellationToken);

        // 先校验并推进状态（只在内存里），再动库存：
        // 反过来会出现"库存已扣、任务却因为状态不符提交失败"——货出了账没变
        task.Submit();

        var materialCode = await MaterialCodeAsync(task.MaterialId, cancellationToken);

        // 从这里开始一个事务：任务状态 + 库存扣减 + 剩余释放 + 单据回写
        await using var scope = await transactions.BeginAsync(_db, cancellationToken);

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
        await scope.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "拣货提交 单号={OrderNo} 行={LineNo} 物料={MaterialCode} 数量={Qty} 从={FromLocation} 到={ToLocation} 操作人={OperatorId}",
            task.TaskNo,
            task.RequisitionOrderLineNo?.ToString() ?? "-",
            materialCode,
            task.PickedQuantity.Value,
            "-",
            "-",
            task.OperatorId?.ToString() ?? "-");
    }

    private async Task<string> MaterialCodeAsync(long materialId, CancellationToken cancellationToken) =>
        await _masterData.Materials
            .AsNoTracking()
            .Where(x => x.Id == materialId)
            .Select(x => x.MaterialCode)
            .FirstOrDefaultAsync(cancellationToken)
        ?? "-";

    private async Task<PickTask> LoadAsync(long id, CancellationToken cancellationToken) =>
        await _db.PickTasks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new DomainException($"拣货任务 {id} 不存在。");
}
