using Wms.Contracts.Inventory;

namespace Wms.Application.Inventory;

/// <summary>
/// 入库专用的库存写入口。
///
/// 为什么是"入库专用"而不是一个通用的 IInventoryService？
/// 因为通用接口会不断长方法（收货、上架、拣货、盘点、冻结…），
/// 最后变成一个谁也说不清边界、谁都能改库存的上帝接口。
/// 按业务动作拆成三个窄接口（入库 / 出库 / 盘点），
/// 每个域的代码只能拿到自己那一个 —— 出库代码里根本没有"收货入库"这个方法可调。
///
/// 这条约束的意义在出问题时最明显：账实不符时，
/// 只需检查三个 Writer 的调用点，而不是翻遍全项目找 UPDATE 库存的代码。
/// </summary>
public interface IInboundStockWriter
{
    /// <summary>
    /// 收货入库：生成标签并在仓库的收货暂存位增加库存，同时写一条入库流水。
    /// </summary>
    /// <param name="request">入库请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<ReceiveInResult> ReceiveInAsync(ReceiveInRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// 上架：把货从收货暂存位移到正式货位。
    ///
    /// 移库要写**两条**流水（移出为负、移入为正），而不是一条"增量 0"的记录：
    /// 数据库约束要求流水增量不能为 0，而且"从哪来、到哪去"必须分别可查 ——
    /// 一条 0 增量的流水既通不过约束，也回答不了货位的去向。
    /// </summary>
    Task<PutawayStockResult> PutawayAsync(PutawayStockRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// 质检放行：把同一标签的「待检」余额按检验结果拆开。
    ///
    /// 合格部分：待检 −q、同货位可用 +q，写两条 InspectionPass 流水（净 0）；
    /// 不合格部分：待检 −q，写一条 RejectOut 流水（负增量），实物由拒收单走退运。
    ///
    /// 为什么必须由库存域做，而不是在入库用例里改余额？
    /// 因为"改余额必须写流水"这条约束只在这里被保证；用例层直接改，迟早出现
    /// 余额变了、流水没写，对账就永远对不上。
    /// </summary>
    Task<InspectStockResult> InspectAsync(InspectStockRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// 让步接收回补：把质检时扣掉的不合格量重新计入可用余额，并写一条可追溯流水。
    /// </summary>
    Task ConcedeAsync(ConcessionStockRequest request, CancellationToken cancellationToken);

    /// <summary>拒收转冻结：把质检时扣掉的不合格量重新计入冻结余额，等待退运。</summary>
    Task FreezeRejectionAsync(ConcessionStockRequest request, CancellationToken cancellationToken);

    /// <summary>冻结：可用 → 冻结，现存量不变。</summary>
    Task FreezeAsync(StockStatusRequest request, CancellationToken cancellationToken);

    /// <summary>解冻：冻结 → 可用，现存量不变。</summary>
    Task UnfreezeAsync(StockStatusRequest request, CancellationToken cancellationToken);

    /// <summary>库内移库：只改货位，不改状态与总量。</summary>
    Task TransferAsync(StockTransferRequest request, CancellationToken cancellationToken);

    /// <summary>接收确认：在途 → 指定收货货位的可用库存。</summary>
    Task ReceiveFromTransitAsync(StockTransferRequest request, CancellationToken cancellationToken);
}
