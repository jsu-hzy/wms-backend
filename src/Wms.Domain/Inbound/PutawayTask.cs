using Wms.Domain.Common;

namespace Wms.Domain.Inbound;

/// <summary>上架任务状态。</summary>
public enum PutawayTaskStatus : byte
{
    /// <summary>待上架。</summary>
    WaitPutaway = 1,

    /// <summary>已上架。</summary>
    Completed = 2,

    /// <summary>已取消。</summary>
    Cancelled = 3
}

/// <summary>
/// 上架任务：把收进暂存位的货移到正式货位。
///
/// 为什么推荐货位要"生成任务时算好并持久化"，而不是每次扫码现算？
/// 因为现算的结果会飘：库存变了、别的任务先占了货位，同一张任务两次扫码
/// 推荐的货位就不一样，操作员按哪个走都不对。
/// 固化下来才有"系统建议"和"实际执行"可对比，差异本身就是有价值的作业数据。
/// </summary>
public sealed class PutawayTask
{
    /// <summary>主键。</summary>
    public long Id { get; private set; }

    /// <summary>任务号。</summary>
    public string TaskNo { get; private set; } = string.Empty;

    /// <summary>来源收货单。</summary>
    public long ReceiptOrderId { get; private set; }

    /// <summary>标签：这一托货的身份。</summary>
    public long LabelId { get; private set; }

    /// <summary>物料。</summary>
    public long MaterialId { get; private set; }

    /// <summary>上架数量。</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>起始货位（收货暂存位）。</summary>
    public long FromLocationId { get; private set; }

    /// <summary>系统推荐货位（生成时固化）。</summary>
    public long? RecommendedLocationId { get; private set; }

    /// <summary>实际操作货位（可能不等于推荐）。</summary>
    public long? ToLocationId { get; private set; }

    /// <summary>状态。</summary>
    public PutawayTaskStatus Status { get; private set; } = PutawayTaskStatus.WaitPutaway;

    /// <summary>操作人（员工 Id）。</summary>
    public long? OperatorId { get; private set; }

    /// <summary>上架完成时间。</summary>
    public DateTime? PutawayAt { get; private set; }

    /// <summary>创建时间（数据库默认值生成）。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>并发令牌。</summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>生成上架任务。</summary>
    public static PutawayTask Create(
        string taskNo,
        long receiptOrderId,
        long labelId,
        long materialId,
        Quantity quantity,
        long fromLocationId,
        long? recommendedLocationId = null)
    {
        if (string.IsNullOrWhiteSpace(taskNo))
        {
            throw new DomainException("上架任务号不能为空。");
        }

        if (labelId <= 0)
        {
            throw new DomainException("上架任务必须挂标签：没有标签就无法证明移的是哪一托货。");
        }

        if (quantity.IsZero || quantity.IsNegative)
        {
            throw new DomainException("上架数量必须大于 0。");
        }

        if (fromLocationId <= 0)
        {
            throw new DomainException("上架任务必须指定起始货位。");
        }

        if (recommendedLocationId == fromLocationId)
        {
            throw new DomainException("推荐货位不能与起始货位相同，那样上架没有任何意义。");
        }

        return new PutawayTask
        {
            TaskNo = taskNo.Trim(),
            ReceiptOrderId = receiptOrderId,
            LabelId = labelId,
            MaterialId = materialId,
            Quantity = quantity,
            FromLocationId = fromLocationId,
            RecommendedLocationId = recommendedLocationId,
            Status = PutawayTaskStatus.WaitPutaway
        };
    }

    /// <summary>
    /// 完成上架。
    /// 目标货位可以与推荐不同 —— 现场常常因为货位被占而临时改放，
    /// 系统该记录真实位置，而不是逼着人按建议走。
    /// </summary>
    public void Complete(long toLocationId, long? operatorId, DateTime occurredAt)
    {
        if (Status != PutawayTaskStatus.WaitPutaway)
        {
            throw new DomainException($"任务 {TaskNo} 当前为 {Status}，只有待上架状态才能完成。");
        }

        if (toLocationId <= 0)
        {
            throw new DomainException("必须指定实际上架货位。");
        }

        if (toLocationId == FromLocationId)
        {
            throw new DomainException("目标货位与起始货位相同，货没有移动，不能记为已完成。");
        }

        ToLocationId = toLocationId;
        OperatorId = operatorId;
        PutawayAt = occurredAt;
        Status = PutawayTaskStatus.Completed;
    }

    /// <summary>取消任务（货还在暂存位）。</summary>
    public void Cancel()
    {
        if (Status != PutawayTaskStatus.WaitPutaway)
        {
            throw new DomainException($"任务 {TaskNo} 当前为 {Status}，只有待上架状态才能取消。");
        }

        Status = PutawayTaskStatus.Cancelled;
    }
}
