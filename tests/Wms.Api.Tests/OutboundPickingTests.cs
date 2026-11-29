using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wms.Application.Outbound;
using Wms.Infrastructure.Persistence.Inventory;
using Wms.Infrastructure.Persistence.Outbound;

namespace Wms.Api.Tests;

/// <summary>
/// 拣货按行扣减（B3-c / 缺陷 R01）。
///
/// 改造前 `IssueOutAsync` 只按「单号」匹配占用：一张要料单有多行时，
/// 先提交的任务会吃掉别的行的占用，表现出来就是**拣 A 料却扣了 B 料的库存**。
/// 界面看不出异常，只有对账或盘点才会发现两种物料一多一少。
///
/// 本用例故意**先提交第 2 行**的任务：旧实现下第 2 行的扣减会命中第 1 行的占用，
/// 断言必然失败；按行匹配后，两行各扣各的。
/// </summary>
public sealed class OutboundPickingTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";
    private const string RequisitionsPath = "/api/outbound/requisitions";
    private const string TasksPath = "/api/outbound/pick-tasks";

    private static readonly string[] AllPermissions =
    [
        "masterdata.view", "masterdata.write",
        "inbound.view", "inbound.receive", "inbound.inspect", "inbound.putaway",
        "outbound.pick.claim", "outbound.pick.submit", "outbound.ship", "inventory.view"
    ];

    [Fact]
    public async Task 多行要料单_各行只扣自己的物料()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialA = await CreateStockedMaterialAsync(client, 20m);
        var materialB = await CreateStockedMaterialAsync(client, 15m);

        const decimal quantityA = 5m;
        const decimal quantityB = 4m;

        var beforeA = await OnHandAsync(client, materialA);
        var beforeB = await OnHandAsync(client, materialB);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[]
            {
                new { materialId = materialA, unitCode = "KG", requestedQuantity = quantityA },
                new { materialId = materialB, unitCode = "KG", requestedQuantity = quantityB }
            }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var tasks = await TasksOfAsync(client, requisitionNo);
        Assert.Equal(2, tasks.Count);

        var taskA = tasks.Single(x => x.MaterialId == materialA);
        var taskB = tasks.Single(x => x.MaterialId == materialB);

        // 关键顺序：先拣第 2 行（B）。旧实现下 B 的提交会占用 A 的分配记录。
        await PickAsync(client, taskB.Id, quantityB);
        await PickAsync(client, taskA.Id, quantityA);

        var afterA = await OnHandAsync(client, materialA);
        var afterB = await OnHandAsync(client, materialB);

        Assert.Equal(beforeA - quantityA, afterA);
        Assert.Equal(beforeB - quantityB, afterB);

        // 流水也要对得上：每种物料只有一条对应数量的 PickOut
        var movesA = await PickOutsAsync(materialA);
        var movesB = await PickOutsAsync(materialB);

        Assert.Contains(movesA, m => m == -quantityA);
        Assert.Contains(movesB, m => m == -quantityB);
        Assert.DoesNotContain(movesA, m => m == -quantityB);
        Assert.DoesNotContain(movesB, m => m == -quantityA);
    }

    [Fact]
    public async Task 重复提交拣货被拒_库存不再变化()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(client, 10m);
        const decimal quantity = 3m;

        var before = await OnHandAsync(client, materialId);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var task = (await TasksOfAsync(client, requisitionNo)).Single();
        await PickAsync(client, task.Id, quantity);

        var again = await client.PostAsync($"{TasksPath}/{task.Id}/submit", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        Assert.Equal(before - quantity, await OnHandAsync(client, materialId));
    }

    [Fact]
    public async Task 拣货中释放被拒_且不得提前放掉库存()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialA = await CreateStockedMaterialAsync(client, 10m);
        var materialB = await CreateStockedMaterialAsync(client, 10m);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[]
            {
                new { materialId = materialA, unitCode = "KG", requestedQuantity = 3m },
                new { materialId = materialB, unitCode = "KG", requestedQuantity = 2m }
            }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var requisitionId = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        // 只拣第 1 行 → 单据进入「拣货中」，此时释放应当被拒
        var tasks = await TasksOfAsync(client, requisitionNo);
        await PickAsync(client, tasks.Single(x => x.MaterialId == materialA).Id, 3m);

        var allocatedBefore = await AllocatedAsync(client, materialB);

        var release = await client.PostAsync($"{RequisitionsPath}/{requisitionId}/release", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, release.StatusCode);

        // 关键：被拒时第 2 行的占用必须原样还在。
        // 旧实现先释放库存、再校验单据状态，结果 422 了但库存已经被放掉（R08）
        Assert.Equal(allocatedBefore, await AllocatedAsync(client, materialB));
        Assert.Equal(2m, await AllocatedAsync(client, materialB));
    }

    [Fact]
    public async Task 部分消耗后释放_只回退未消耗的数量()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(client, 10m);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 5m } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // 直接调库存写入口模拟“拣了 2 件、单据还没提交”的中间态
        using var scope = factory.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<IOutboundStockWriter>();

        await writer.IssueOutAsync(
            new IssueOutRequest(materialId, 2m, requisitionNo, 1),
            CancellationToken.None);

        var released = await writer.ReleaseAsync(requisitionNo, CancellationToken.None);

        Assert.Equal(1, released);

        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        var list = rows!;

        // 现存 8（已拣 2 件）、已分配 0（剩余 3 件已释放）、可用 8
        Assert.Equal(8m, list.Sum(x => x.OnHand));
        Assert.Equal(0m, list.Sum(x => x.Allocated));
        Assert.Equal(8m, list.Sum(x => x.Available));
    }

    [Fact]
    public async Task 扫错物料标签被拒_且不累加已拣数量()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var stockA = await CreateStockedWithLabelAsync(client, 5m);
        var stockB = await CreateStockedWithLabelAsync(client, 5m);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId = stockA.MaterialId, unitCode = "KG", requestedQuantity = 5m } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var task = (await TasksOfAsync(client, requisitionNo)).Single();

        await client.PostAsync($"{TasksPath}/{task.Id}/claim?operatorId=1", null);
        await client.PostAsync($"{TasksPath}/{task.Id}/start", null);

        // 扫 B 的标签 → 422
        var wrongLabel = await client.PostAsync(
            $"{TasksPath}/{task.Id}/scan?quantity=5&labelCode={stockB.LabelCode}", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongLabel.StatusCode);

        // 扫对的标签 → 204；能成功说明上一次失败没有把已拣数量加上去
        var rightLabel = await client.PostAsync(
            $"{TasksPath}/{task.Id}/scan?quantity=5&labelCode={stockA.LabelCode}", null);

        Assert.Equal(HttpStatusCode.NoContent, rightLabel.StatusCode);

        // 成功和失败两次扫码都要落库，并且操作人取自令牌（不是请求参数）
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OutboundDbContext>();
        var scans = await db.PickTaskScans.AsNoTracking()
            .Where(x => x.PickTaskId == task.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();

        Assert.Equal(2, scans.Count);
        Assert.Equal(2, (byte)scans[0].ScanResult);
        Assert.Equal(1, (byte)scans[1].ScanResult);
        Assert.All(scans, x => Assert.Equal(1L, x.OperatorId));
        Assert.Equal(stockB.LabelCode, scans[0].LabelCode);
    }

    [Fact]
    public async Task 部分拣货提交后_剩余占用自动释放()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(client, 10m);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 10m } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var task = (await TasksOfAsync(client, requisitionNo)).Single();

        await client.PostAsync($"{TasksPath}/{task.Id}/claim?operatorId=1", null);
        await client.PostAsync($"{TasksPath}/{task.Id}/start", null);
        await client.PostAsync($"{TasksPath}/{task.Id}/scan?quantity=6", null);
        var submit = await client.PostAsync($"{TasksPath}/{task.Id}/submit", null);

        Assert.Equal(HttpStatusCode.NoContent, submit.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OutboundDbContext>();
        var outbox = await db.OutboxMessages.AsNoTracking()
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        Assert.NotNull(outbox);
        Assert.Contains("PickTaskSubmittedEvent", outbox!.EventType);

        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        var list = rows!;

        // 拣了 6：现存 4；没拣的 4 必须放回可用，而不是一直锁在分配里
        Assert.Equal(4m, list.Sum(x => x.OnHand));
        Assert.Equal(0m, list.Sum(x => x.Allocated));
        Assert.Equal(4m, list.Sum(x => x.Available));
    }

    [Fact]
    public async Task 未到待发货就发货_被拒且库存不动()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(client, 5m);

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 5m } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var requisitionId = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        // 单据还在「已分配」：此时发货必须被拒，且不能把货挪进在途仓（R07）
        var ship = await client.PostAsync($"{RequisitionsPath}/{requisitionId}/ship", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, ship.StatusCode);
        Assert.Equal(5m, await OnHandAsync(client, materialId));

        var detail = await client.GetFromJsonAsync<RequisitionDetail>($"{RequisitionsPath}/{requisitionId}");
        Assert.Equal(2, detail!.Status);
    }

    [Fact]
    public async Task 并发提交同一任务_库存只扣一次且状态一致()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(client, 10m);
        const decimal quantity = 4m;

        var requisitionNo = UniqueCode("REQ");
        var created = await client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(client),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var requisitionId = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var task = (await TasksOfAsync(client, requisitionNo)).Single();
        await client.PostAsync($"{TasksPath}/{task.Id}/claim?operatorId=1", null);
        await client.PostAsync($"{TasksPath}/{task.Id}/start", null);
        await client.PostAsync($"{TasksPath}/{task.Id}/scan?quantity={quantity}", null);

        var before = await OnHandAsync(client, materialId);

        // 两个请求同时提交：库存扣减与任务状态在同一事务里，
        // 失败的那个必须整体回滚，不能"扣了库存却没提交任务"
        var responses = await Task.WhenAll(
            client.PostAsync($"{TasksPath}/{task.Id}/submit", null),
            client.PostAsync($"{TasksPath}/{task.Id}/submit", null));

        var succeeded = responses.Count(r => r.StatusCode == HttpStatusCode.NoContent);

        Assert.True(
            succeeded == 1,
            $"预期恰好一个成功，实际 {succeeded}；状态：{string.Join(",", responses.Select(r => (int)r.StatusCode))}");

        // 只扣一次
        Assert.Equal(before - quantity, await OnHandAsync(client, materialId));

        // 任务与单据状态一致（都到待发货）
        var detail = await client.GetFromJsonAsync<RequisitionDetail>($"{RequisitionsPath}/{requisitionId}");
        Assert.Equal(4, detail!.Status);

        var tasks = await TasksOfAsync(client, requisitionNo);
        Assert.Equal(4, tasks.Single().Status);
    }

    [Fact]
    public async Task 账号未绑定员工时不能领取任务()
    {
        var admin = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateStockedMaterialAsync(admin, 5m);

        var requisitionNo = UniqueCode("REQ");
        var created = await admin.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo,
            warehouseId = await WarehouseIdAsync(admin),
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 2m } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var task = (await TasksOfAsync(admin, requisitionNo)).Single();

        // 令牌里没有 employee_id：不能领，且任务必须仍是待领取
        var unbound = factory.CreateClientWithoutEmployee("outbound.pick.claim");
        var claim = await unbound.PostAsync($"{TasksPath}/{task.Id}/claim", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, claim.StatusCode);
        Assert.Equal(1, (await TasksOfAsync(admin, requisitionNo)).Single().Status);
    }

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    /// <summary>建一个免检物料并一次性收货，保证有确定可分配量。</summary>
    [Fact]
    public async Task 分页参数超过上限返回400()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var response = await client.GetAsync($"{TasksPath}?page=1&pageSize=5000");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 分页结果不重叠且total正确()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var first = await client.GetFromJsonAsync<PagedTaskResult>($"{TasksPath}?page=1&pageSize=2");
        var second = await client.GetFromJsonAsync<PagedTaskResult>($"{TasksPath}?page=2&pageSize=2");

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(1, first!.Page);
        Assert.Equal(2, first.PageSize);
        Assert.True(first.Total >= 2);
        Assert.Equal(first.Total, second!.Total);

        var firstIds = first.Items.Select(x => x.Id).ToHashSet();
        var secondIds = second.Items.Select(x => x.Id).ToHashSet();

        Assert.Empty(firstIds.Intersect(secondIds));
    }

    private sealed record PagedTaskResult(
        List<TaskRow> Items,
        int Page,
        int PageSize,
        int Total);

    private static async Task<long> CreateStockedMaterialAsync(HttpClient client, decimal quantity) =>
        (await CreateStockedWithLabelAsync(client, quantity)).MaterialId;

    /// <summary>同上，另外返回这一托货的标签码（扫码校验要用）。</summary>
    private static async Task<(long MaterialId, string LabelCode)> CreateStockedWithLabelAsync(
        HttpClient client,
        decimal quantity)
    {
        var material = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("PKMAT"),
            materialName = "拣货验证物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, material.StatusCode);
        var materialId = (await material.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");
        var receiptNo = UniqueCode("RC");

        var receipt = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo,
            warehouseId = await WarehouseIdAsync(client),
            sourceType = 1,
            supplierId = partners!.First().Id,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        var receiptId = (await receipt.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var received = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "PK-B01"
        });

        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);

        // 标签码约定为「收货单号-行号」
        return (materialId, $"{receiptNo}-1");
    }

    private static async Task<decimal> WarehouseIdAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        return warehouses!.First(x => !x.IsVirtual).Id;
    }

    private static async Task<List<TaskRow>> TasksOfAsync(HttpClient client, string requisitionNo)
    {
        // 测试库会累积历史任务，单一状态可能超过 take=200 把目标任务截掉；
        // 按状态分别取再合并，保证刚创建/刚提交的任务一定在结果里。
        var tasks = new List<TaskRow>();

        foreach (var status in new byte[] { 1, 2, 3, 4 })
        {
            var rows = await client.GetFromJsonAsync<List<TaskRow>>(
                $"{TasksPath}?take=200&status={status}");

            tasks.AddRange(rows!);
        }

        return tasks
            .Where(x => x.RequisitionNo == requisitionNo)
            .DistinctBy(x => x.Id)
            .ToList();
    }

    private static async Task PickAsync(HttpClient client, long taskId, decimal quantity)
    {
        foreach (var step in new[]
        {
            $"{TasksPath}/{taskId}/claim?operatorId=1",
            $"{TasksPath}/{taskId}/start",
            $"{TasksPath}/{taskId}/scan?quantity={quantity}",
            $"{TasksPath}/{taskId}/submit"
        })
        {
            var response = await client.PostAsync(step, null);
            Assert.True(response.IsSuccessStatusCode, $"{step} -> {(int)response.StatusCode}");
        }
    }

    private static async Task<decimal> OnHandAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        return rows!.Sum(x => x.OnHand);
    }

    private static async Task<decimal> AllocatedAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        return rows!.Sum(x => x.Allocated);
    }

    /// <summary>直接读流水：验证"扣的是哪种物料、扣了多少"，接口层没有原始流水列表。</summary>
    private async Task<List<decimal>> PickOutsAsync(long materialId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        return await db.Transactions
            .AsNoTracking()
            .Where(x => x.MaterialId == materialId && (byte)x.MoveType == 4)   // 4 = PickOut
            .Select(x => x.QuantityDelta)
            .ToListAsync();
    }

    // ── 只读形状 ──────────────────────────────────────

    private sealed record CreatedId(long Id);

    private sealed record RequisitionDetail(long Id, byte Status);

    private sealed record TaskRow(long Id, string RequisitionNo, long MaterialId, byte Status);

    private sealed record BalanceRow(decimal OnHand, decimal Allocated, decimal Available);

    private sealed record WarehouseRow(long Id, long WarehouseId, bool IsVirtual);

    private sealed record PartnerRow(long Id);
}
