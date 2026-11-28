using Wms.Domain.Common;
using Wms.Domain.Outbound;

namespace Wms.Domain.Tests.Outbound;

/// <summary>
/// 要料单规则测试。
///
/// 重点是"分配"与"释放"这对动作的边界：
/// 单据状态只能由单据推进、已拣货的行不许释放、没有分配到货的单据不许标成已分配。
/// </summary>
public sealed class RequisitionOrderTests
{
    private static RequisitionOrder NewOrder() => RequisitionOrder.Create(
        requisitionNo: "REQ-202611170001",
        warehouseId: 1,
        requesterDept: "装配一车间",
        requesterName: "张三",
        priority: RequisitionPriority.Urgent);

    [Fact]
    public void 新建要料单默认状态为新建()
    {
        var order = NewOrder();

        Assert.Equal(RequisitionOrderStatus.Created, order.Status);
        Assert.Equal(RequisitionPriority.Urgent, order.Priority);
    }

    [Fact]
    public void 加行应汇总申请数量并按序编号()
    {
        var order = NewOrder();

        order.AddLine(materialId: 1, unitCode: "KG", requestedQuantity: Quantity.Of(10m));
        order.AddLine(materialId: 2, unitCode: "PCS", requestedQuantity: Quantity.Of(5m));

        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(15m, order.TotalRequestedQuantity.Value);
        Assert.Equal([1, 2], order.Lines.Select(x => x.LineNumber).ToArray());
    }

    [Fact]
    public void 没有分配到货的单据不能标记已分配()
    {
        var order = NewOrder();
        order.AddLine(1, "KG", Quantity.Of(10m));

        var ex = Assert.Throws<DomainException>(() => order.MarkAllocated());

        // 部分分配到一半却标成已分配，计划员会以为货齐了，缺的部分再没人跟
        Assert.Contains("没有分配到库存", ex.Message);
    }

    [Fact]
    public void 全部分配后可以标记已分配()
    {
        var order = NewOrder();
        order.AddLine(1, "KG", Quantity.Of(10m));
        order.RecordAllocation(1, Quantity.Of(10m));

        order.MarkAllocated();

        Assert.Equal(RequisitionOrderStatus.Allocated, order.Status);
    }

    [Fact]
    public void 释放占用后单据回到新建且行分配归零()
    {
        var order = NewOrder();
        order.AddLine(1, "KG", Quantity.Of(10m));
        order.RecordAllocation(1, Quantity.Of(10m));
        order.MarkAllocated();

        order.ReleaseAllocations();

        Assert.Equal(RequisitionOrderStatus.Created, order.Status);
        Assert.Equal(0m, order.GetLine(1).AllocatedQuantity.Value);
        Assert.Equal(RequisitionLineStatus.WaitAllocate, order.GetLine(1).Status);
    }

    [Fact]
    public void 已拣货的行不能释放占用()
    {
        var order = NewOrder();
        var line = order.AddLine(1, "KG", Quantity.Of(10m));
        order.RecordAllocation(1, Quantity.Of(10m));
        order.MarkAllocated();

        // 该行已开始拣货：货已经离开货架，只能走退货，不能靠释放占用抹掉
        line.MarkPicked(Quantity.Of(10m));

        Assert.Throws<DomainException>(() => order.ReleaseAllocations());
    }

    /// <summary>
    /// 测试里给行指定 Id：真实环境由数据库自增，内存里 new 出来的行 Id 都是 0，
    /// 而 RecordPicked 按行 Id 定位，多行场景必须能区分。
    /// </summary>
    private static void SetLineId(RequisitionOrderLine line, long id) =>
        typeof(RequisitionOrderLine).GetProperty(nameof(RequisitionOrderLine.Id))!.SetValue(line, id);

    [Fact]
    public void 单行拣完后单据转为待发货()
    {
        var order = NewOrder();
        var line = order.AddLine(1, "KG", Quantity.Of(5m));
        SetLineId(line, 101);
        order.RecordAllocation(1, Quantity.Of(5m));
        order.MarkAllocated();

        order.RecordPicked(101, Quantity.Of(5m));

        Assert.Equal(RequisitionOrderStatus.ToShip, order.Status);
        Assert.Equal(RequisitionLineStatus.Picked, order.GetLine(1).Status);
    }

    [Fact]
    public void 多行只拣一行时单据为拣货中()
    {
        var order = NewOrder();
        var first = order.AddLine(1, "KG", Quantity.Of(5m));
        var second = order.AddLine(2, "KG", Quantity.Of(3m));
        SetLineId(first, 201);
        SetLineId(second, 202);
        order.RecordAllocation(1, Quantity.Of(5m));
        order.RecordAllocation(2, Quantity.Of(3m));
        order.MarkAllocated();

        order.RecordPicked(201, Quantity.Of(5m));

        // 还有一行没拣就标待发货，现场会缺料
        Assert.Equal(RequisitionOrderStatus.Picking, order.Status);
    }

    [Fact]
    public void 拣货回写未知行应被拒绝()
    {
        var order = NewOrder();
        order.AddLine(1, "KG", Quantity.Of(5m));
        order.RecordAllocation(1, Quantity.Of(5m));
        order.MarkAllocated();

        Assert.Throws<DomainException>(() => order.RecordPicked(9999, Quantity.Of(5m)));
    }

    [Fact]
    public void 申请数量必须大于零()
    {
        var order = NewOrder();

        Assert.Throws<DomainException>(() => order.AddLine(1, "KG", Quantity.Zero));
    }

    [Fact]
    public void 分配数量不能超过申请数量()
    {
        var order = NewOrder();
        order.AddLine(1, "KG", Quantity.Of(10m));
        order.RecordAllocation(1, Quantity.Of(10m));

        // 再分配就等于替客户多占了别人的货
        Assert.Throws<DomainException>(() => order.RecordAllocation(1, Quantity.Of(1m)));
    }

    /// <summary>造一张推进到「待发货」的单据（全部分配 + 全部拣完）。</summary>
    private static RequisitionOrder ReadyToShipOrder()
    {
        var order = NewOrder();
        var line = order.AddLine(1, "KG", Quantity.Of(10m));
        SetLineId(line, 401);
        order.RecordAllocation(1, Quantity.Of(10m));
        order.MarkAllocated();
        order.RecordPicked(401, Quantity.Of(10m));   // 全部拣完 → ToShip

        return order;
    }

    [Fact]
    public void 待发货的单据发货后转为待接收()
    {
        var order = ReadyToShipOrder();
        Assert.Equal(RequisitionOrderStatus.ToShip, order.Status);

        order.MarkShipped();

        // 「待接收」这个状态一直存在但从没被使用；不推进的话，
        // 看板上"还等着发"的单里会混着一批已经在途的
        Assert.Equal(RequisitionOrderStatus.ToReceive, order.Status);
    }

    [Fact]
    public void 还没拣完的单据不能标记已发货()
    {
        var order = NewOrder();
        var line = order.AddLine(1, "KG", Quantity.Of(10m));
        SetLineId(line, 501);
        order.RecordAllocation(1, Quantity.Of(10m));
        order.MarkAllocated();   // 状态 = 已分配(2)

        var ex = Assert.Throws<DomainException>(() => order.MarkShipped());

        Assert.Contains("待发货", ex.Message);
    }

    [Fact]
    public void 重复标记已发货应被拒绝()
    {
        var order = ReadyToShipOrder();
        order.MarkShipped();

        // 第二次调用说明上游没做幂等；领域层必须拦住，
        // 否则状态可能被推回/跳过，看板统计就乱了
        Assert.Throws<DomainException>(() => order.MarkShipped());
    }

    [Fact]
    public void 已发货的单_后到的拣货回写不能把状态拉回待发货()
    {
        var order = NewOrder();
        var line = order.AddLine(1, "KG", Quantity.Of(10m));
        SetLineId(line, 601);
        order.RecordAllocation(1, Quantity.Of(10m));
        order.MarkAllocated();

        // 分两批拣（跨库区会拆成两张任务单，先后提交）
        order.RecordPicked(601, Quantity.Of(5m));
        Assert.Equal(RequisitionOrderStatus.ToShip, order.Status);

        order.MarkShipped();
        Assert.Equal(RequisitionOrderStatus.ToReceive, order.Status);

        order.RecordPicked(601, Quantity.Of(5m));

        // 后到的回写只能补数量，不能把状态倒退；
        // 否则看板上"待发货"重新出现，计划员会以为还要再发一次（R09）
        Assert.Equal(RequisitionOrderStatus.ToReceive, order.Status);
    }
}
