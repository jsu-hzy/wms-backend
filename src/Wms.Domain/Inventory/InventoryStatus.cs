namespace Wms.Domain.Inventory;

/// <summary>
/// 库存状态。同一个物料在同一货位上，可能同时存在「可用」和「待检」两份库存，
/// 所以状态是库存记录的组成部分，而不是单据的属性。
///
/// 显式写数字（= 1、= 2）而不是靠默认顺序：
/// 数据库里存的是 int，一旦有人调整枚举顺序，历史数据语义就全变了。
/// 显式赋值等于把「1 就是可用」这件事钉死。
/// </summary>
public enum InventoryStatus
{
    /// <summary>可用：可以被要料单分配。</summary>
    Available = 1,

    /// <summary>待检：IQC 还没出结果，不能分配，但实物已经在货位上。</summary>
    Inspection = 2,

    /// <summary>冻结：质量异常或人工锁库，不参与可用量计算。</summary>
    Frozen = 3,

    /// <summary>在途：已发货、还没被接收方确认。通常挂在"在途虚拟仓"下。</summary>
    InTransit = 4
}
