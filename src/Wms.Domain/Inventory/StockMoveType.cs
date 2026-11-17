namespace Wms.Domain.Inventory;

/// <summary>
/// 库存流水类型。每一种类型对应一个业务动作，
/// 看流水就能还原「这个货位上的数量是怎么变成现在这样的」。
///
/// 记录流水是整个系统可信度的基础：
/// 只存余额表的话，一旦账实不符，你只知道「现在是多少」，不知道「谁改的、什么时候改的、改成多少」。
/// </summary>
public enum StockMoveType
{
    /// <summary>收货入库：供应商送货，数量进入收货暂存位。</summary>
    ReceiveIn = 1,

    /// <summary>上架：从收货暂存位移到正式货位。总量不变，只改货位分布。</summary>
    Putaway = 2,

    /// <summary>质检放行：待检 → 可用。数量不变，状态变。</summary>
    InspectionPass = 3,

    /// <summary>拣货出库：库存减少。</summary>
    PickOut = 4,

    /// <summary>发货转在途：从实际仓转入在途虚拟仓。总量不变，仓库变。</summary>
    ShipToTransit = 5,

    /// <summary>接收确认：从在途仓转入收货仓。</summary>
    ReceiveFromTransit = 6,

    /// <summary>拒收退回：库存扣回。</summary>
    RejectOut = 7,

    /// <summary>盘点调整：盘盈或盘亏。</summary>
    StocktakeAdjust = 8,

    /// <summary>库内移库：货位变更，总量不变。</summary>
    Transfer = 9,

    /// <summary>冻结 / 解冻：可用量变，现存量不变。</summary>
    Freeze = 10,

    Unfreeze = 11
}
