using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wms.Application.Inventory;
using Wms.Domain.Common;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.Inventory;
using Wms.Infrastructure.Persistence.MasterData;

namespace Wms.Api.Tests;

/// <summary>
/// B6 横切能力验收：TraceId / ProblemDetails traceId / 业务日志作用域 /
/// 快照幂等 / 对账只告警 / 测试宿主不启动每日任务。
/// </summary>
public sealed class ObservabilityAndMaintenanceTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";

    private static readonly string[] AllPermissions =
    [
        "masterdata.view", "masterdata.write",
        "inbound.view", "inbound.receive", "inbound.inspect", "inbound.concession", "inbound.putaway",
        "outbound.pick.claim", "outbound.pick.submit", "outbound.ship", "inventory.view", "report.view"
    ];

    [Fact]
    public async Task T_B6_01_合法TraceId原样回写响应头()
    {
        var client = factory.CreateClient();
        const string traceId = "4bf92f3577b34da6a3ce929d0e0e4736";

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Trace-Id", traceId);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(traceId, response.Headers.GetValues("X-Trace-Id").Single());
    }

    [Fact]
    public async Task T_B6_02_未带TraceId时生成32位hex()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var traceId = response.Headers.GetValues("X-Trace-Id").Single();
        Assert.Matches("^[0-9a-f]{32}$", traceId);
    }

    [Fact]
    public async Task T_B6_03_422响应体traceId与响应头一致()
    {
        var client = factory.CreateClientWithPermissions("masterdata.write");

        var response = await client.PostAsJsonAsync(MaterialsPath, new { });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var headerTraceId = response.Headers.GetValues("X-Trace-Id").Single();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(headerTraceId, body.RootElement.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task T_B6_04_点收日志带本次TraceId作用域()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);
        var materialId = await CreateMaterialAsync(client);
        var receiptId = await CreateReceiptAsync(client, materialId);

        var received = await ReceiveAsync(client, receiptId);

        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);
        var traceId = received.Headers.GetValues("X-Trace-Id").Single();

        // 按 TraceId 精确匹配，而不是"取最后 N 条"：
        // 后者依赖执行顺序，将来若打开测试并行（AssemblyInfo 目前是关闭的）会误取别的用例的日志。
        var entry = TestLogSink.Snapshot()
            .LastOrDefault(x =>
                x.Category.Contains("ReceiptOrderCommands", StringComparison.Ordinal)
                && x.Level == LogLevel.Information
                && x.Message.Contains("收货点收", StringComparison.Ordinal)
                && x.Scope.TryGetValue("TraceId", out var id)
                && id?.ToString() == traceId);

        Assert.NotNull(entry);
        Assert.True(entry!.Scope.TryGetValue("TraceId", out var scopeTraceId));
        Assert.Equal(traceId, scopeTraceId?.ToString());
    }

    [Fact]
    public async Task T_B6_05_同一天重复维护快照不翻倍()
    {
        using var scope = factory.Services.CreateScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<IDailyMaintenance>();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var date = DateOnly.FromDateTime(DateTime.Today);

        var first = await maintenance.RunOnceAsync(date, CancellationToken.None);
        var countAfterFirst = await db.InventorySnapshots
            .AsNoTracking()
            .CountAsync(x => x.SnapshotDate == date);

        var second = await maintenance.RunOnceAsync(date, CancellationToken.None);
        var countAfterSecond = await db.InventorySnapshots
            .AsNoTracking()
            .CountAsync(x => x.SnapshotDate == date);

        Assert.Equal(0, second.SnapshotRowsWritten);
        Assert.Equal(countAfterFirst, countAfterSecond);
        Assert.True(countAfterFirst >= first.SnapshotRowsWritten);
    }

    [Fact]
    public async Task T_B6_06_对账差异只告警写审计且不改余额()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var master = scope.ServiceProvider.GetRequiredService<MasterDataDbContext>();
        var maintenance = scope.ServiceProvider.GetRequiredService<IDailyMaintenance>();

        var date = DateOnly.FromDateTime(DateTime.Today);
        var dateKey = date.ToString("yyyy-MM-dd");
        long? labelId = null;
        long? balanceId = null;

        try
        {
            // 同一天重复跑时审计只写一次；测试先把今天旧的审计清掉，保证本次能观察到新增。
            var oldAudits = await db.AuditLogs
                .Where(x => x.EntityName == "InventoryReconciliation" && x.EntityId == dateKey)
                .ToListAsync();

            if (oldAudits.Count > 0)
            {
                db.AuditLogs.RemoveRange(oldAudits);
                await db.SaveChangesAsync();
            }

            var location = await (
                from l in master.Locations.AsNoTracking()
                join z in master.Zones.AsNoTracking() on l.ZoneId equals z.Id
                select new { LocationId = l.Id, ZoneId = z.Id, z.WarehouseId })
                .FirstAsync();

            var materialId = await master.Materials
                .AsNoTracking()
                .Select(x => x.Id)
                .FirstAsync();

            var label = Label.Create(
                labelCode: $"ZZ-B6-{Guid.NewGuid():N}"[..24],
                materialId,
                unitCode: "KG",
                initialQuantity: Quantity.Of(5m),
                sourceType: LabelSourceType.Purchase);

            db.Labels.Add(label);
            await db.SaveChangesAsync();
            labelId = label.Id;

            var balance = InventoryBalance.Create(
                label.Id,
                materialId,
                location.WarehouseId,
                location.ZoneId,
                location.LocationId);

            balance.Increase(Quantity.Of(5m));
            db.Balances.Add(balance);
            await db.SaveChangesAsync();
            balanceId = balance.Id;

            var result = await maintenance.RunOnceAsync(date, CancellationToken.None);

            Assert.True(result.MismatchCount >= 1);

            var reloaded = await db.Balances
                .AsNoTracking()
                .FirstAsync(x => x.Id == balance.Id);

            Assert.Equal(5m, reloaded.OnHand.Value);

            var audit = await db.AuditLogs
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.EntityName == "InventoryReconciliation" && x.EntityId == dateKey);

            Assert.NotNull(audit);
        }
        finally
        {
            // 造的数据必须清掉，避免把测试库越养越脏；清理顺序：余额先于标签。
            if (balanceId is long bid)
            {
                var balance = await db.Balances.FirstOrDefaultAsync(x => x.Id == bid);

                if (balance is not null)
                {
                    db.Balances.Remove(balance);
                }
            }

            if (labelId is long lid)
            {
                var label = await db.Labels.FirstOrDefaultAsync(x => x.Id == lid);

                if (label is not null)
                {
                    db.Labels.Remove(label);
                }
            }

            var audits = await db.AuditLogs
                .Where(x => x.EntityName == "InventoryReconciliation" && x.EntityId == dateKey)
                .ToListAsync();

            db.AuditLogs.RemoveRange(audits);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public void T_B6_07_测试宿主不启动每日维护任务()
    {
        var hostedServices = factory.Services.GetServices<IHostedService>();

        Assert.DoesNotContain(hostedServices, service =>
            service.GetType().Name == "DailyMaintenanceWorker");
    }

    private static async Task<long> CreateMaterialAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("ZZ-B6-MAT"),
            materialName = "B6 观测测试物料",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdRow>())!.Id;
    }

    private static async Task<long> CreateReceiptAsync(HttpClient client, long materialId)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");
        var partners = await client.GetFromJsonAsync<List<IdRow>>("/api/master-data/partners?partnerType=1");

        var response = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo = UniqueCode("ZZ-B6-RC"),
            warehouseId = warehouses!.First(x => !x.IsVirtual).Id,
            sourceType = 1,
            supplierId = partners!.First().Id,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = 3m } }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdRow>())!.Id;
    }

    private static async Task<HttpResponseMessage> ReceiveAsync(HttpClient client, long receiptId)
    {
        var response = await client.PostAsJsonAsync($"{ReceiptsPath}/{receiptId}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = 3m,
            rejectedQuantity = 0m,
            batchNo = "B6-B01"
        });

        return response;
    }

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid():N}"[..24];

    private sealed record IdRow(long Id);

    private sealed record WarehouseRow(long Id, bool IsVirtual);
}
