using Microsoft.EntityFrameworkCore;
using Wms.Application.Outbound;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.Inventory;

namespace Wms.Infrastructure.Persistence.Outbound.Commands;

/// <summary>
/// 孤儿占用巡检与释放。
///
/// 这里同时用到库存上下文（占用记录）和出库上下文（要料单），
/// 属于运维视角的跨域读取 —— 它是"体检工具"，不参与业务写入路径，
/// 所以放在 Infrastructure 而不是塞进任何一个域的用例里。
/// </summary>
internal sealed class AllocationAdmin(
    InventoryDbContext inventoryDb,
    OutboundDbContext outboundDb,
    IOutboundStockWriter stockWriter) : IAllocationAdmin
{
    public async Task<IReadOnlyList<OrphanAllocationInfo>> ListOrphansAsync(CancellationToken cancellationToken)
    {
        // 占用中、且来源单号在同一次查询里能对上的，才算"有主"
        var activeSourceNos = await inventoryDb.Allocations
            .AsNoTracking()
            .Where(x => x.Status == AllocationStatus.Active)
            .Select(x => x.SourceNo)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (activeSourceNos.Count == 0)
        {
            return [];
        }

        var existingSourceNos = await outboundDb.RequisitionOrders
            .AsNoTracking()
            .Where(x => activeSourceNos.Contains(x.RequisitionNo))
            .Select(x => x.RequisitionNo)
            .ToListAsync(cancellationToken);

        var orphanSourceNos = activeSourceNos.Except(existingSourceNos).ToList();

        if (orphanSourceNos.Count == 0)
        {
            return [];
        }

        // 只把孤儿单号的记录取回来，在内存里汇总。
        // 不写成 GroupBy + Sum(x => x.Quantity.Value)：Quantity 是值对象 + 值转换器，
        // 这种"属性里再取属性"的求和无法翻译成 SQL（本项目已踩过三次）。
        // 孤儿记录数量极少，物化后求和是可接受的。
        var rows = await inventoryDb.Allocations
            .AsNoTracking()
            .Where(x => x.Status == AllocationStatus.Active && orphanSourceNos.Contains(x.SourceNo))
            .Select(x => new { x.SourceNo, x.Quantity })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => x.SourceNo)
            .Select(g => new OrphanAllocationInfo(
                g.Key,
                g.Count(),
                g.Sum(x => x.Quantity.Value)))
            .ToList();
    }

    public async Task<int> ReleaseBySourceNoAsync(string sourceNo, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceNo))
        {
            throw new DomainException("必须指定来源单号。");
        }

        // 复用业务释放逻辑，保证"余额 Allocated 与占用记录成对回退"只有一处实现
        return await stockWriter.ReleaseAsync(sourceNo.Trim(), cancellationToken);
    }
}
