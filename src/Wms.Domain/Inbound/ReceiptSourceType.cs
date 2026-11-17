namespace Wms.Domain.Inbound;

/// <summary>
/// 收货来源：采购收货 / 生产入库 / 退货入库。
///
/// 为什么要区分来源？因为它决定三件事：
/// 1. 供应商是否必填（生产入库没有供应商）；
/// 2. 上游单号指向什么（采购订单 / 工单 / 原发货单）；
/// 3. 成本核算口径不同（采购价 / 生产成本 / 原售价）。
/// </summary>
public enum ReceiptSourceType : byte
{
    /// <summary>采购收货：供应商必填。</summary>
    Purchase = 1,

    /// <summary>生产入库：自产成品/半成品，无供应商。</summary>
    Production = 2,

    /// <summary>退货入库：客户退回来的货。</summary>
    Return = 3
}
