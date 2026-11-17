using Wms.Domain.Common;
using Wms.Domain.Inbound;

namespace Wms.Domain.Tests.Inbound;

/// <summary>
/// 上架任务的规则测试。
///
/// 核心是两条"防呆"：没有标签不能上架（否则无法证明移的是哪一托货），
/// 目标货位等于起始货位不能算完成（货没动却记完成，等于账上凭空多一次作业）。
/// </summary>
public sealed class PutawayTaskTests
{
    private static PutawayTask NewTask() => PutawayTask.Create(
        taskNo: "PA-ZZ-RC-0001-1",
        receiptOrderId: 1,
        labelId: 10,
        materialId: 1,
        quantity: Quantity.Of(96m),
        fromLocationId: 1,
        recommendedLocationId: 3);

    [Fact]
    public void 新建任务应处于待上架()
    {
        var task = NewTask();

        Assert.Equal(PutawayTaskStatus.WaitPutaway, task.Status);
        Assert.Equal(3, task.RecommendedLocationId);
        Assert.Null(task.ToLocationId);
    }

    [Fact]
    public void 没有标签不能上架()
    {
        // 没有标签就无法证明移的是哪一托货，出了差异也查不出来
        Assert.Throws<DomainException>(() => PutawayTask.Create(
            taskNo: "PA-X",
            receiptOrderId: 1,
            labelId: 0,
            materialId: 1,
            quantity: Quantity.Of(10m),
            fromLocationId: 1));
    }

    [Fact]
    public void 推荐货位不能等于起始货位()
    {
        Assert.Throws<DomainException>(() => PutawayTask.Create(
            taskNo: "PA-Y",
            receiptOrderId: 1,
            labelId: 10,
            materialId: 1,
            quantity: Quantity.Of(10m),
            fromLocationId: 1,
            recommendedLocationId: 1));
    }

    [Fact]
    public void 完成上架应记录实际货位与时间()
    {
        var task = NewTask();

        task.Complete(toLocationId: 5, operatorId: 2, occurredAt: new DateTime(2026, 11, 17, 20, 0, 0));

        Assert.Equal(PutawayTaskStatus.Completed, task.Status);
        Assert.Equal(5, task.ToLocationId);
        Assert.Equal(2, task.OperatorId);
        Assert.NotNull(task.PutawayAt);
    }

    [Fact]
    public void 目标货位与起始货位相同不能记为完成()
    {
        var task = NewTask();

        Assert.Throws<DomainException>(() =>
            task.Complete(toLocationId: 1, operatorId: null, occurredAt: DateTime.Now));
    }

    [Fact]
    public void 已完成的任务不能重复完成()
    {
        var task = NewTask();
        task.Complete(5, null, DateTime.Now);

        Assert.Throws<DomainException>(() => task.Complete(6, null, DateTime.Now));
    }

    [Fact]
    public void 已完成的任务不能取消()
    {
        var task = NewTask();
        task.Complete(5, null, DateTime.Now);

        Assert.Throws<DomainException>(() => task.Cancel());
    }
}
