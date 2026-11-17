namespace Wms.Domain.MasterData;

/// <summary>
/// 往来单位类型。供应商和客户合并成一张表，用这个枚举区分角色。
///
/// 为什么合并：两者字段完全相同（编码/名称/联系人/电话/地址/是否启用），
/// 分成两张表会产生两套几乎一样的 CRUD 和两个几乎一样的界面。
///
/// 为什么不用两个 bool（IsSupplier / IsCustomer）？
/// 布尔组合有 4 种状态，其中"都不是"是非法状态。
/// 枚举天然只有 3 个合法值，非法状态不可表示。
/// </summary>
public enum PartnerType : byte
{
    /// <summary>供应商：只管收我的货。</summary>
    Supplier = 1,

    /// <summary>客户：只管收我的货发出去。</summary>
    Customer = 2,

    /// <summary>两者都是：既供货又收货（委外加工、关联公司常见）。</summary>
    Both = 3
}
