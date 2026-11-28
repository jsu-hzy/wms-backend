namespace Wms.Application.Outbound;

/// <summary>
/// 出库专用的库存写入口。
///
/// 与入库的 <c>IInboundStockWriter</c> 是对称设计：出库域拿不到库存 DbContext，
/// 想占用、扣减库存只能通过这里。三个方法对应出库链路的三个动库存时刻：
/// 分配（只加 Allocated）、拣货（OnHand 与 Allocated 同减）、发货转在途（换仓库）。
///
/// 为什么不合到 IInboundStockWriter 里做成一个"库存操作接口"？
/// 因为合并后，入库代码就能调用"拣货出库"这种完全没有语义的方法；
/// 拆开之后，每个域在有编译期约束的情况下只能做自己该做的事。
/// </summary>
public interface IOutboundStockWriter
{
    /// <summary>
    /// 分配库存：在展开的可用余额里锁定数量，并登记占用记录。
    /// 分配不到足够数量时抛出业务异常，不会"部分成功"。
    /// </summary>
    Task<AllocateResult> AllocateAsync(AllocateRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// 一次分配多行（同一张要料单的所有明细）。
    ///
    /// 为什么必须批量，而不是在用例里逐行调 <see cref="AllocateAsync"/>？
    /// 因为逐行调用会产生多个独立事务：第 3 行分不到货时，前两行已经 commit，
    /// 库存被占着但单据不存在 —— 只能人工释放。
    /// 批量分配把所有行放进同一个事务，要么全成功，要么全回滚。
    /// </summary>
    Task<IReadOnlyList<AllocateResult>> AllocateBatchAsync(
        IReadOnlyList<AllocateRequest> requests,
        CancellationToken cancellationToken);

    /// <summary>
    /// 释放某张单据占用的全部库存（任务取消、要料撤销）。
    ///
    /// 必须按来源单号释放，而不是按余额：同一余额可能被多张单占用，
    /// 按余额释放会释放掉别人的份额。
    /// </summary>
    /// <param name="sourceNo">来源单号。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>释放的占用条数。</returns>
    Task<int> ReleaseAsync(string sourceNo, CancellationToken cancellationToken);

    /// <summary>
    /// 释放某一行的占用（部分拣货后回退剩余量）。
    ///
    /// 为什么要按行而不是按单？一张单多行时，只拣完第 1 行就顺手整单释放，
    /// 会把第 2 行还在拣的占用一起放掉 —— 那正是 R08 的另一面。
    /// </summary>
    /// <param name="sourceNo">来源单号。</param>
    /// <param name="sourceLineNo">来源行号。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>释放的占用条数。</returns>
    Task<int> ReleaseLineAsync(string sourceNo, int sourceLineNo, CancellationToken cancellationToken);

    /// <summary>
    /// 扫码校验：确认扫到的标签确实是任务要的货，且可用、未过期、在本库区。
    ///
    /// 为什么放在库存域？"这个标签是什么物料、在哪、什么状态、是否过期"
    /// 只有库存域有这些数据；出库域拿着任务单查不到标签。
    /// </summary>
    Task EnsureScannableAsync(
        long materialId,
        long zoneId,
        string labelCode,
        CancellationToken cancellationToken);

    /// <summary>
    /// 拣货出库：把已占用的库存真正扣掉，并写一条出库流水。
    ///
    /// 必须按占用记录扣，不能直接扣余额 —— 那样会绕过"先分配再出库"的保护，
    /// 把超卖的口子重新打开（<c>InventoryBalance.IssueOut</c> 里也有同样的校验，两层防线）。
    /// </summary>
    Task<IssueOutResult> IssueOutAsync(IssueOutRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// 发货转在途：把已拣出的货登记到在途虚拟仓。
    ///
    /// 为什么不是"直接扣掉"？因为货确实还在公司资产里，只是不在任何实体货架上。
    /// 扣掉会让账实不符；挂到在途仓才能回答"这批货现在在哪"。
    /// 接收方确认后，再从在途仓转到对方库存（M7 之后的内容）。
    /// </summary>
    /// <param name="sourceNo">来源单号（要料单号）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<ShipToTransitResult> ShipToTransitAsync(string sourceNo, CancellationToken cancellationToken);
}

/// <summary>发货转在途结果。</summary>
/// <param name="SourceNo">来源单号。</param>
/// <param name="TransferredQuantity">转入在途的数量合计。</param>
/// <param name="AffectedLabels">涉及的标签数。</param>
public sealed record ShipToTransitResult(
    string SourceNo,
    decimal TransferredQuantity,
    int AffectedLabels);

/// <summary>拣货出库请求。</summary>
/// <param name="MaterialId">物料。</param>
/// <param name="Quantity">拣货数量。</param>
/// <param name="SourceNo">来源单号（要料单号）。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record IssueOutRequest(
    long MaterialId,
    decimal Quantity,
    string SourceNo,
    int? SourceLineNo = null);

/// <summary>拣货出库结果。</summary>
/// <param name="MaterialId">物料。</param>
/// <param name="IssuedQuantity">实际扣减数量。</param>
/// <param name="OnHandDecreased">受影响的余额条数。</param>
public sealed record IssueOutResult(
    long MaterialId,
    decimal IssuedQuantity,
    int OnHandDecreased);

/// <summary>分配请求。</summary>
/// <param name="MaterialId">物料。</param>
/// <param name="WarehouseId">发货仓库。</param>
/// <param name="Quantity">需要分配的数量。</param>
/// <param name="SourceNo">来源单号（要料单号）。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record AllocateRequest(
    long MaterialId,
    long WarehouseId,
    decimal Quantity,
    string SourceNo,
    int? SourceLineNo = null);

/// <summary>
/// 分配结果。
/// <see cref="Allocations"/> 记录拆到了哪几条余额上（可能跨货位/跨标签）。
/// </summary>
/// <param name="MaterialId">物料。</param>
/// <param name="TotalAllocated">分配总量。</param>
/// <param name="Allocations">逐条占用明细。</param>
public sealed record AllocateResult(
    long MaterialId,
    decimal TotalAllocated,
    IReadOnlyList<AllocationLine> Allocations);

/// <summary>一条占用明细。</summary>
/// <param name="BalanceId">余额。</param>
/// <param name="LabelId">标签。</param>
/// <param name="LocationId">货位。</param>
/// <param name="ZoneId">库区（任务单按库区分派）。</param>
/// <param name="Quantity">占用数量。</param>
public sealed record AllocationLine(
    long BalanceId,
    long LabelId,
    long LocationId,
    long ZoneId,
    decimal Quantity);
