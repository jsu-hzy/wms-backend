namespace Wms.Domain.Outbound;

/// <summary>
/// 拣货任务单状态。
///
/// 注意：不要和「要料单状态」共用一套枚举。
/// 实习时见过的坑是：两个单据都用一个 char 字段存状态，
/// 结果要料单的 1 表示"新建"，任务单的 1 表示"待领取"，
/// PDA 端又用 2 表示"待领取" —— 同一个数字三种含义，代码里全是魔法值。
/// 每种单据用自己的枚举，是消除这类混乱最直接的办法。
///
/// 状态流转（箭头表示允许的迁移）：
///
///   WaitClaim ──Claim()──> WaitPick ──StartPicking()──> Picking
///       │                     │                            │
///       │                     └────────Submit()────────────┘
///       │                                  │
///       │                                  ▼
///       └──────Cancel()──────> Cancelled  ToShip
/// </summary>
public enum PickTaskStatus
{
    /// <summary>待领取：任务单已生成并分配到库区，等操作员在 PDA 上领取。</summary>
    WaitClaim = 1,

    /// <summary>待拣货：已被某人领取，但还没开始扫描。</summary>
    WaitPick = 2,

    /// <summary>拣货中：正在扫码拣货。</summary>
    Picking = 3,

    /// <summary>待发货：拣完了，等装车发货。</summary>
    ToShip = 4,

    /// <summary>待接收：货已发出，等接收方确认。</summary>
    ToReceive = 5,

    /// <summary>部分接收：接收方只收了一部分（可能分批发运）。</summary>
    PartReceived = 6,

    /// <summary>已完成。</summary>
    Completed = 7,

    /// <summary>已取消：只有还没开始拣货的任务单才能取消。</summary>
    Cancelled = 8
}
