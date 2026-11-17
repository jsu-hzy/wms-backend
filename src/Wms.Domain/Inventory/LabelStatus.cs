namespace Wms.Domain.Inventory;

/// <summary>
/// 标签状态。与库存状态是两回事：
/// 库存状态说的是"这批货能不能被分配"（可用/待检/冻结/在途），
/// 标签状态说的是"这张身份证还有没有效"。
/// 混成一个字段会导致"想冻结数量却把标签作废了"这类事故。
/// </summary>
public enum LabelStatus : byte
{
    /// <summary>正常：可用于记账与移库。</summary>
    Normal = 1,

    /// <summary>已用尽：数量已归零，保留用于追溯。</summary>
    Consumed = 2,

    /// <summary>作废：录错或破损重打，不再参与任何业务。</summary>
    Voided = 3
}

/// <summary>标签来源：这批货是怎么来的。</summary>
public enum LabelSourceType : byte
{
    /// <summary>采购收货。</summary>
    Purchase = 1,

    /// <summary>生产入库。</summary>
    Production = 2,

    /// <summary>退货入库。</summary>
    Return = 3,

    /// <summary>拆托生成：一个大标签拆成若干小标签。</summary>
    Split = 4
}
