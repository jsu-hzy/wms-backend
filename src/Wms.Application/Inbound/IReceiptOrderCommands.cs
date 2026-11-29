using Wms.Contracts.Common;
using Wms.Contracts.Inbound;

namespace Wms.Application.Inbound;

/// <summary>
/// 收货单写用例。
///
/// 注意这里**没有** putaway（上架）方法：
/// 上架要真正改库存，而改库存必须经库存域的 <c>IInboundStockWriter</c>。
/// 那个接口和实现属于 M5，硬在这里塞一个半成品只会留下"点了上架但库存没动"的坑。
/// 所以在 M5 落地前，上架入口先不暴露 —— 少一个能点坏数据的按钮。
/// </summary>
public interface IReceiptOrderCommands
{
    /// <summary>新建收货单（含明细），返回 Id。</summary>
    Task<long> CreateAsync(CreateReceiptOrderRequest request, CancellationToken cancellationToken);

    /// <summary>点收某一行；全部行收完时单据自动转为「已收货」。</summary>
    Task ReceiveLineAsync(long id, ReceiveLineRequest request, CancellationToken cancellationToken);

    /// <summary>开始质检（已收 → 质检中）。</summary>
    Task StartInspectionAsync(long id, int lineNumber, CancellationToken cancellationToken);

    /// <summary>
    /// 提交质检结果（质检中 → 合格 / 部分合格 / 不合格）。
    ///
    /// 这一步会**真正改库存**：合格量从待检转可用，不合格量扣减并生成拒收单。
    /// 返回质检摘要，让调用方不必再查三个接口才知道结果。
    /// </summary>
    Task<InspectionResultDto> SubmitInspectionAsync(long id, SubmitInspectionRequest request, CancellationToken cancellationToken);

    /// <summary>某张收货单的质检记录（按行可以多次检验）。</summary>
    Task<IReadOnlyList<InspectionDto>> ListInspectionsAsync(long receiptOrderId, CancellationToken cancellationToken);

    /// <summary>拒收单列表（按状态筛选）。</summary>
    Task<IReadOnlyList<RejectOrderDto>> ListRejectionsAsync(byte? status, int take, CancellationToken cancellationToken);

    /// <summary>
    /// 处置拒收单：退回供应商或报废。
    ///
    /// 库存已在质检时扣减，这里只收口状态 —— 货的账在判定那一刻就已经定了，
    /// 再扣一次就是重复扣减。
    /// </summary>
    Task HandleRejectionAsync(long rejectOrderId, HandleRejectRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// 上架：把该行已合格的货从收货暂存位移到目标货位，并生成上架任务记录。
    /// 只有「合格」状态的行允许上架 —— 不合格品上架等于把不良品混进可用库存。
    /// </summary>
    Task<PutawayResultDto> PutawayLineAsync(long id, int lineNumber, long targetLocationId, CancellationToken cancellationToken);

    /// <summary>让步接收：审批放行某张拒收单对应的不合格量。</summary>
    Task<ConcessionResultDto> ApproveConcessionAsync(
        long receiptOrderId,
        long rejectOrderId,
        ConcessionRequest request,
        CancellationToken cancellationToken);

    /// <summary>拒收转冻结待退：回补冻结库存并收口拒收单。</summary>
    Task FreezeRejectionAsync(long rejectOrderId, CancellationToken cancellationToken);

    /// <summary>取消单据。只有「待收货」状态允许。</summary>
    Task CancelAsync(long id, CancellationToken cancellationToken);
}

/// <summary>收货单查询。</summary>
public interface IReceiptOrderQueries
{
    /// <summary>按 Id 取详情（含明细行），不存在返回 null。</summary>
    Task<ReceiptOrderDto?> GetAsync(long id, CancellationToken cancellationToken);

    /// <summary>列表，按状态筛选。</summary>
    Task<IReadOnlyList<ReceiptOrderDto>> ListAsync(byte? status, int take, CancellationToken cancellationToken);

    /// <summary>分页列表：返回总条数与当前页。</summary>
    Task<PagedResult<ReceiptOrderDto>> ListPagedAsync(
        byte? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}
