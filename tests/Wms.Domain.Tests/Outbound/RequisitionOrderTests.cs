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
}
