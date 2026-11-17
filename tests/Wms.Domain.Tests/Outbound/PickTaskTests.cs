using Wms.Domain.Common;
using Wms.Domain.Outbound;

namespace Wms.Domain.Tests.Outbound;

/// <summary>
/// 拣货任务单状态机测试。
///
/// 这组测试的作用不只是"防回归"，更是<b>把状态图画成了可执行的代码</b>：
/// 想确认允许哪些迁移，看这里比看文档快，而且文档会过期，测试不会。
///
/// 字段口径与 dbo.PickTask 一致：物料、库区、领取人都用 Id。
/// </summary>
public sealed class PickTaskTests
{
    private const long PickerA = 101;
    private const long PickerB = 102;

    private static PickTask NewTask() => PickTask.Create(
        taskNo: "PICK20261117000001",
        requisitionNo: "REQ20261117000001",
        warehouseId: 1,
        zoneId: 2,
        materialId: 1,
        unitCode: "KG",
        requiredQuantity: Quantity.Of(10m),
        allocatedQuantity: Quantity.Of(10m));

    [Fact]
    public void 新建的任务单应处于待领取状态()
    {
        var task = NewTask();

        Assert.Equal(PickTaskStatus.WaitClaim, task.Status);
        Assert.Null(task.OperatorId);
        Assert.Equal(0m, task.PickedQuantity.Value);
        Assert.Equal(10m, task.RemainingQuantity.Value);
    }

    [Fact]
    public void 领取后应变为待拣货并记录操作员()
    {
        var task = NewTask();

        task.Claim(PickerA);

        Assert.Equal(PickTaskStatus.WaitPick, task.Status);
        Assert.Equal(PickerA, task.OperatorId);
        Assert.NotNull(task.ClaimedAt);
    }

    [Fact]
    public void 同一张任务单不能被领取两次()
    {
        var task = NewTask();
        task.Claim(PickerA);

        // 第二次领取必须被拦住：否则两个人会拣同一批货
        var ex = Assert.Throws<DomainException>(() => task.Claim(PickerB));

        Assert.Contains("无法执行「领取」", ex.Message);
        // 状态不能被第二次领取改动
        Assert.Equal(PickerA, task.OperatorId);
    }

    [Fact]
    public void 未领取的任务单不能直接开始拣货()
    {
        var task = NewTask();

        Assert.Throws<DomainException>(() => task.StartPicking());
    }

    [Fact]
    public void 拣货数量累加超过需求时应被拒绝()
    {
        var task = NewTask();
        task.Claim(PickerA);
        task.StartPicking();
        task.Scan(Quantity.Of(8m));

        // 需求 10，已拣 8，再扫 3 应该失败
        var ex = Assert.Throws<DomainException>(() => task.Scan(Quantity.Of(3m)));

        Assert.Contains("拣货数量超出需求", ex.Message);
        // 失败的扫码不能改动已拣数量
        Assert.Equal(8m, task.PickedQuantity.Value);
    }

    [Fact]
    public void 未拣任何物料时不能提交()
    {
        var task = NewTask();
        task.Claim(PickerA);
        task.StartPicking();

        Assert.Throws<DomainException>(() => task.Submit());
    }

    [Fact]
    public void 提交后应变为待发货并产生领域事件()
    {
        var task = NewTask();
        task.Claim(PickerA);
        task.StartPicking();
        task.Scan(Quantity.Of(10m));

        task.Submit();

        Assert.Equal(PickTaskStatus.ToShip, task.Status);
        Assert.NotNull(task.SubmittedAt);

        // 事件只是登记在聚合里，没有发出去
        var domainEvent = Assert.Single(task.DomainEvents);
        var submitted = Assert.IsType<PickTaskSubmittedEvent>(domainEvent);
        Assert.Equal(1L, submitted.MaterialId);
        Assert.Equal(10m, submitted.PickedQuantity);
    }

    [Fact]
    public void 已开始拣货的任务单不能取消()
    {
        var task = NewTask();
        task.Claim(PickerA);
        task.StartPicking();
        task.Scan(Quantity.Of(1m));

        var ex = Assert.Throws<DomainException>(() => task.Cancel("物料有问题"));

        Assert.Contains("不允许取消", ex.Message);
    }

    [Fact]
    public void 未领取的任务单可以取消且必须记录原因()
    {
        var task = NewTask();

        task.Cancel("要料单撤销");

        Assert.Equal(PickTaskStatus.Cancelled, task.Status);
        Assert.Equal("要料单撤销", task.CancelReason);
    }

    [Fact]
    public void 取消失败时状态不被改动()
    {
        var task = NewTask();

        // 空原因必须被拒绝：取消不写原因，事后无法判断是缺料还是单录错
        Assert.Throws<DomainException>(() => task.Cancel("   "));
        Assert.Equal(PickTaskStatus.WaitClaim, task.Status);
    }

    [Fact]
    public void 预留数量不能超过需求数量()
    {
        var ex = Assert.Throws<DomainException>(() => PickTask.Create(
            taskNo: "PICK-002",
            requisitionNo: "REQ-002",
            warehouseId: 1,
            zoneId: 2,
            materialId: 2,
            unitCode: "KG",
            requiredQuantity: Quantity.Of(5m),
            allocatedQuantity: Quantity.Of(8m)));

        Assert.Contains("预留数量不能超过需求数量", ex.Message);
    }

    [Fact]
    public void 任务单必须来源于要料单()
    {
        Assert.Throws<DomainException>(() => PickTask.Create(
            taskNo: "PICK-003",
            requisitionNo: "  ",
            warehouseId: 1,
            zoneId: 2,
            materialId: 1,
            unitCode: "KG",
            requiredQuantity: Quantity.Of(5m),
            allocatedQuantity: Quantity.Of(5m)));
    }
}
