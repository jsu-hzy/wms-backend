using Wms.Domain.Common;
using Wms.Domain.Stocktake;

namespace Wms.Domain.Tests.Stocktake;

/// <summary>
/// 盘点单状态机测试。
///
/// 重点不是"能建单"，而是两条硬规则：
/// 1. 没录完全部实盘数不能完成 —— 漏盘的行按"账实相符"处理是自欺欺人；
/// 2. 已过账的行不能再改 —— 否则账面已经调平，单据还能被改出新的差异。
/// </summary>
public sealed class StocktakePlanTests
{
    private static StocktakePlan NewPlan() => StocktakePlan.Create(
        planNo: "ST-20261120-01",
        warehouseId: 1,
        plannedDate: new DateOnly(2026, 11, 20),
        mode: StocktakeMode.Dynamic,
        planName: "月末盘点");

    private static StocktakeLine AddLine(StocktakeTask task, decimal book) =>
        task.AddLine(
            balanceId: 1,
            labelId: 1,
            materialId: 1,
            locationId: 3,
            unitCode: "KG",
            batchNo: "B001",
            bookQuantity: Quantity.Of(book),
            snapshotAt: new DateTime(2026, 11, 20, 9, 0, 0));

    [Fact]
    public void 建计划必须有仓库()
    {
        Assert.Throws<DomainException>(() => StocktakePlan.Create(
            planNo: "ST-X",
            warehouseId: 0,
            plannedDate: new DateOnly(2026, 11, 20)));
    }

    [Fact]
    public void 没有盘点任务不能开始()
    {
        var plan = NewPlan();

        var ex = Assert.Throws<DomainException>(() => plan.Start(DateTime.Now));

        Assert.Contains("没有盘点任务", ex.Message);
    }

    [Fact]
    public void 开始后计划与任务都进入进行中()
    {
        var plan = NewPlan();
        var task = plan.AddTask("ST-01-2", zoneId: 2);
        AddLine(task, 10m);

        plan.Start(DateTime.Now);

        Assert.Equal(StocktakePlanStatus.InProgress, plan.Status);
        Assert.Equal(StocktakeTaskStatus.Counting, task.Status);
        Assert.NotNull(task.StartedAt);
    }

    [Fact]
    public void 还有未录数的行时不能完成()
    {
        var plan = NewPlan();
        var task = plan.AddTask("ST-01-2", zoneId: 2);
        var line1 = AddLine(task, 10m);
        AddLine(task, 5m);

        plan.Start(DateTime.Now);
        line1.RecordCount(Quantity.Of(10m), 1, DateTime.Now);

        // 漏盘的行不能默认"账实相符"
        Assert.Throws<DomainException>(() => plan.Complete(DateTime.Now));
        Assert.Equal(StocktakePlanStatus.InProgress, plan.Status);
    }

    [Fact]
    public void 全部录完后可以完成()
    {
        var plan = NewPlan();
        var task = plan.AddTask("ST-01-2", zoneId: 2);
        AddLine(task, 10m).RecordCount(Quantity.Of(9m), 1, DateTime.Now);

        plan.Start(DateTime.Now);
        // 上面先录数再开始，这里再录一次确保状态正确
        foreach (var line in plan.AllLines)
        {
            line.RecordCount(line.CountedQuantity ?? Quantity.Of(9m), 1, DateTime.Now);
        }

        plan.Complete(DateTime.Now);

        Assert.Equal(StocktakePlanStatus.Completed, plan.Status);
        Assert.Equal(StocktakeTaskStatus.Completed, task.Status);
    }

    [Fact]
    public void 已过账的行不能再改实盘数()
    {
        var line = AddLine(NewPlanWithTask(), 10m);
        line.RecordCount(Quantity.Of(8m), 1, DateTime.Now);
        line.MarkPosted();

        Assert.Throws<DomainException>(() => line.RecordCount(Quantity.Of(7m), 1, DateTime.Now));
    }

    [Fact]
    public void 有差异的行才算需要调整()
    {
        var line = AddLine(NewPlanWithTask(), 10m);

        line.RecordCount(Quantity.Of(10m), 1, DateTime.Now);
        Assert.False(line.HasVariance);

        line.RecordCount(Quantity.Of(7m), 1, DateTime.Now);
        Assert.True(line.HasVariance);
    }

    [Fact]
    public void 进行中的计划不能取消()
    {
        var plan = NewPlan();
        var task = plan.AddTask("ST-01-2", zoneId: 2);
        AddLine(task, 10m);
        plan.Start(DateTime.Now);

        Assert.Throws<DomainException>(() => plan.Cancel());
    }

    private static StocktakeTask NewPlanWithTask()
    {
        var plan = NewPlan();
        return plan.AddTask("ST-01-2", zoneId: 2);
    }
}
