using Wms.Contracts.Inventory;

namespace Wms.Application.Inventory;

/// <summary>
/// 入库专用的库存写入口。
///
/// 为什么是"入库专用"而不是一个通用的 IInventoryService？
/// 因为通用接口会不断长方法（收货、上架、拣货、盘点、冻结…），
/// 最后变成一个谁也说不清边界、谁都能改库存的上帝接口。
/// 按业务动作拆成三个窄接口（入库 / 出库 / 盘点），
/// 每个域的代码只能拿到自己那一个 —— 出库代码里根本没有"收货入库"这个方法可调。
///
/// 这条约束的意义在出问题时最明显：账实不符时，
/// 只需检查三个 Writer 的调用点，而不是翻遍全项目找 UPDATE 库存的代码。
/// </summary>
public interface IInboundStockWriter
{
    /// <summary>
    /// 收货入库：生成标签并在仓库的收货暂存位增加库存，同时写一条入库流水。
    /// </summary>
    /// <param name="request">入库请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<ReceiveInResult> ReceiveInAsync(ReceiveInRequest request, CancellationToken cancellationToken);
}
