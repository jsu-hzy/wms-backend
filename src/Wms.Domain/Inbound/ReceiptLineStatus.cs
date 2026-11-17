namespace Wms.Domain.Inbound;

/// <summary>
/// 收货单行状态：待收 → 已收 → 质检中 → 合格/不合格 → 已上架。
///
/// 为什么行状态与单状态要分开？
/// 一张单有 5 行，可能 3 行上架了、1 行在检、1 行不合格。
/// 单状态只能表示"整体大概到哪一步了"，真正决定能不能继续操作的是行状态。
/// 只有行状态才是真相，单状态是给看板用的汇总。
/// </summary>
public enum ReceiptLineStatus : byte
{
    /// <summary>待收。</summary>
    WaitReceive = 1,

    /// <summary>已收：实物已点数入库到暂存位。</summary>
    Received = 2,

    /// <summary>质检中：已生成 IQC 单，等结果。</summary>
    Inspecting = 3,

    /// <summary>合格：可以生成上架任务。</summary>
    Qualified = 4,

    /// <summary>不合格：走拒收单流程，不能上架。</summary>
    Unqualified = 5,

    /// <summary>已上架：货已到最终货位。</summary>
    Putaway = 6
}
