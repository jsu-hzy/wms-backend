namespace Wms.Domain.Inbound;

/// <summary>
/// 收货单状态。数据库 CHECK (Status BETWEEN 1 AND 5)，与这里一一对应。
///
/// 为什么单据状态要独立枚举而不复用别的单据的？
/// 因为"1"在不同单据里含义不同（收货单 1 = 待收货，拣货单 1 = 待领取）。
/// 复用枚举写出来的代码，读的人永远要回去查"这张单的 1 是什么"，
/// 而串错一个值不会编译报错，只会让状态乱跳。
/// </summary>
public enum ReceiptOrderStatus : byte
{
    /// <summary>待收货：单据已建，货还没到。</summary>
    WaitReceive = 1,

    /// <summary>已收货：所有行都完成了点收。</summary>
    Received = 2,

    /// <summary>质检中：至少有一行在检。</summary>
    Inspecting = 3,

    /// <summary>已完成：所有行都已上架或已判不合格并拒收。</summary>
    Completed = 4,

    /// <summary>已取消：不是删除，历史仍可查。</summary>
    Cancelled = 5
}
