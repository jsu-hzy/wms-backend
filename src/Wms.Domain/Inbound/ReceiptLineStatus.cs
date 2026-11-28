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
    Putaway = 6,

    /// <summary>
    /// 部分合格：同一行既有合格品也有不合格品。
    ///
    /// 为什么必须单独一个状态，而不是继续用「合格」？
    /// 10 件到货、8 件合格、2 件不合格是最常见的场景。
    /// 若整行记成「合格」，上架时就会把 2 件不良品一起上架；
    /// 若整行记成「不合格」，8 件好货就永远上不了架。
    /// 状态必须能表达"这一行还有一部分要上架"，规则才不会漏回用例层。
    /// </summary>
    PartiallyQualified = 7,

    /// <summary>
    /// 全拒收：点收时实收与拒收相等（或实收为 0），整行没有可检、可上架的货。
    ///
    /// 与「不合格」的区别：不合格是质检判的，全拒收是收货现场判的，从未进过检验。
    /// 两者的后续动作也不同——全拒收直接退运，不合格可能走让步接收。
    /// </summary>
    Rejected = 8
}
