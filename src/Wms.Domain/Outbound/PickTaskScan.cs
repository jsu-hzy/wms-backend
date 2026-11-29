namespace Wms.Domain.Outbound;

/// <summary>扫码结果。失败也要留痕，否则"扫错了但系统没记录"无法追责。</summary>
public enum PickTaskScanResult : byte
{
    /// <summary>扫码通过。</summary>
    Success = 1,

    /// <summary>扫码被拒（标签不对、过期、库区不符等）。</summary>
    Failed = 2
}

/// <summary>
/// 拣货扫码记录。
///
/// 为什么失败扫描也要落库？现场最常见的错误是"扫了但没反应"，
/// 没有记录就分不清是没扫上、扫错了还是系统漏处理。
/// </summary>
public sealed class PickTaskScan
{
    public long Id { get; private set; }

    /// <summary>所属拣货任务。</summary>
    public long PickTaskId { get; private set; }

    /// <summary>解析出的标签 Id；扫错码时可能为空。</summary>
    public long? LabelId { get; private set; }

    /// <summary>原始扫码内容，失败时也要保留。</summary>
    public string? LabelCode { get; private set; }

    public long? LocationId { get; private set; }

    /// <summary>本次申报数量。</summary>
    public decimal ScannedQuantity { get; private set; }

    public PickTaskScanResult ScanResult { get; private set; }

    /// <summary>失败原因；成功时为空。</summary>
    public string? FailReason { get; private set; }

    /// <summary>操作人（员工 Id），取自登录令牌。</summary>
    public long? OperatorId { get; private set; }

    public DateTime ScannedAt { get; private set; }

    private PickTaskScan()
    {
    }

    public static PickTaskScan Create(
        long pickTaskId,
        long? labelId,
        string? labelCode,
        long? locationId,
        decimal scannedQuantity,
        PickTaskScanResult scanResult,
        string? failReason,
        long? operatorId,
        DateTime scannedAt)
    {
        if (pickTaskId <= 0)
        {
            throw new Common.DomainException("扫码记录必须挂到拣货任务。");
        }

        if (scannedQuantity <= 0m)
        {
            throw new Common.DomainException("扫码数量必须大于 0。");
        }

        return new PickTaskScan
        {
            PickTaskId = pickTaskId,
            LabelId = labelId,
            LabelCode = labelCode?.Trim() is { Length: > 0 } code ? code[..Math.Min(code.Length, 64)] : null,
            LocationId = locationId,
            ScannedQuantity = scannedQuantity,
            ScanResult = scanResult,
            FailReason = failReason?.Trim() is { Length: > 0 } reason
                ? reason[..Math.Min(reason.Length, 200)]
                : null,
            OperatorId = operatorId,
            ScannedAt = scannedAt
        };
    }
}
