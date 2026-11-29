namespace Wms.Domain.Common;

/// <summary>
/// 写动作的幂等键记录。
///
/// 键由 (Action, SourceNo, SourceLineNo) 三部分组成：
/// Action 区分"收货/质检/上架"，后两者定位到具体单据的具体行。
/// 同键重复请求直接返回第一次的结果，不重复扣减也不重复生成单据。
/// </summary>
public sealed class WriteIdempotency
{
    public long Id { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public string SourceNo { get; private set; } = string.Empty;

    public int? SourceLineNo { get; private set; }

    /// <summary>第一次成功的结果（JSON），供重复请求原样返回。</summary>
    public string? ResultJson { get; private set; }

    public DateTime CreatedAt { get; private set; }

    private WriteIdempotency()
    {
    }

    public static WriteIdempotency Create(
        string action,
        string sourceNo,
        int? sourceLineNo,
        string resultJson)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            throw new DomainException("幂等键必须指定动作。");
        }

        if (string.IsNullOrWhiteSpace(sourceNo))
        {
            throw new DomainException("幂等键必须指定来源单号。");
        }

        return new WriteIdempotency
        {
            Action = action.Trim(),
            SourceNo = sourceNo.Trim(),
            SourceLineNo = sourceLineNo,
            ResultJson = resultJson
        };
    }
}
