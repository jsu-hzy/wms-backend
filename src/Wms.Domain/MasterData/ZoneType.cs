namespace Wms.Domain.MasterData;

/// <summary>
/// 库区类型。
///
/// 为什么每种单据都要独立枚举、且显式赋值？
/// 如果把 1 直接写进代码，将来"1 到底表示收货区还是不良品区"只能靠记忆，
/// 改一个顺序就会让历史数据全部错位。显式赋值把编码钉死，插入新值也不会影响旧值。
///
/// 数据库列是 tinyint 且有 CHECK (ZoneType BETWEEN 1 AND 6)，
/// 映射时用 HasConversion&lt;byte&gt;()，让"枚举 → 数据库"只有一处转换。
/// </summary>
public enum ZoneType : byte
{
    /// <summary>收货区：到货卸货、点数、贴标。</summary>
    Receiving = 1,

    /// <summary>存储区：正常保管，占绝大多数库位。</summary>
    Storage = 2,

    /// <summary>拣货区：从存储区补货到这里，缩短拣货路径。</summary>
    Picking = 3,

    /// <summary>发货区：已拣出待装车。</summary>
    Shipping = 4,

    /// <summary>不良品区：质检不合格、待退货或待报废，禁止分配。</summary>
    Defective = 5,

    /// <summary>在途虚拟库区：配合 Warehouse.IsVirtual 使用。</summary>
    Transit = 6
}
