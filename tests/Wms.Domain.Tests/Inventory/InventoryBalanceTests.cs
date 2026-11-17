using Wms.Domain.Common;
using Wms.Domain.Inventory;

namespace Wms.Domain.Tests.Inventory;

/// <summary>
/// 库存余额测试。重点验证三个数量的口径没有串：
/// 分配只动 Allocated，出库同时动 OnHand 和 Allocated。
/// </summary>
public sealed class InventoryBalanceTests
{
    // 库存的身份是「标签 + 货位 + 状态」：标签 1、物料 1、仓库 1、库区 2、货位 3。
    // 用 Id 而不是编码，是因为表结构已定：余额表存的是冗余 Id，不存编码字符串。
    private static InventoryBalance NewBalance(decimal onHand) =>
        InventoryBalance.Create(
                labelId: 1,
                materialId: 1,
                warehouseId: 1,
                zoneId: 2,
                locationId: 3,
                batchNo: "BATCH-001")
            .Also(b => b.Increase(Quantity.Of(onHand)));

    [Fact]
    public void 入库后现存量增加且可用量同步增加()
    {
        var balance = NewBalance(100m);

        Assert.Equal(100m, balance.OnHand.Value);
        Assert.Equal(0m, balance.Allocated.Value);
        Assert.Equal(100m, balance.Available.Value);
    }

    [Fact]
    public void 分配后现存量不变但可用量减少()
    {
        var balance = NewBalance(100m);

        balance.Allocate(Quantity.Of(30m));

        // 这是最容易被写错的地方：OnHand 是物理数量，不能因为"被占用"就减掉
        Assert.Equal(100m, balance.OnHand.Value);
        Assert.Equal(30m, balance.Allocated.Value);
        Assert.Equal(70m, balance.Available.Value);
    }

    [Fact]
    public void 分配数量超过可用量时应被拒绝()
    {
        var balance = NewBalance(100m);
        balance.Allocate(Quantity.Of(80m));

        // 可用只剩 20，再要 30 必须失败 —— 这是防超卖的核心
        var ex = Assert.Throws<DomainException>(() => balance.Allocate(Quantity.Of(30m)));

        Assert.Contains("库存不足", ex.Message);
    }

    [Fact]
    public void 出库时现存量与分配量同时减少()
    {
        var balance = NewBalance(100m);
        balance.Allocate(Quantity.Of(30m));

        balance.IssueOut(Quantity.Of(30m));

        Assert.Equal(70m, balance.OnHand.Value);
        Assert.Equal(0m, balance.Allocated.Value);
        Assert.Equal(70m, balance.Available.Value);
    }

    [Fact]
    public void 没有分配就直接出库应被拒绝()
    {
        var balance = NewBalance(100m);

        // 跳过分配直接扣货，等于把预留检查绕过去了
        var ex = Assert.Throws<DomainException>(() => balance.IssueOut(Quantity.Of(10m)));

        Assert.Contains("没有走分配流程", ex.Message);
    }

    [Fact]
    public void 释放分配后可用量恢复()
    {
        var balance = NewBalance(100m);
        balance.Allocate(Quantity.Of(30m));

        balance.Release(Quantity.Of(30m));

        Assert.Equal(100m, balance.Available.Value);
    }

    [Fact]
    public void 盘点盘亏超过现存量应被拒绝()
    {
        var balance = NewBalance(10m);

        var ex = Assert.Throws<DomainException>(() => balance.AdjustByStocktake(-20m));

        Assert.Contains("现存量为负数", ex.Message);
    }

    [Fact]
    public void 盘点盘盈应增加现存量()
    {
        var balance = NewBalance(10m);

        balance.AdjustByStocktake(5m);

        Assert.Equal(15m, balance.OnHand.Value);
    }

    [Fact]
    public void 数量精度应保留四位小数且截断入库()
    {
        var quantity = Quantity.Of(1.23456m);

        // 截断而不是四舍五入：多出来的尾数不能让库存凭空变多
        Assert.Equal(1.2345m, quantity.Value);
    }
}

/// <summary>
/// 测试辅助方法。用扩展方法而不是在每个测试里写两行，
/// 是为了让测试的意图（"创建一条有 100 库存的记录"）保持一行。
/// </summary>
internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
