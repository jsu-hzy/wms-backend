using System.Net;
using System.Net.Http.Json;

namespace Wms.Api.Tests;

/// <summary>
/// 写入**成功路径**与并发用例（跑在 WmsDb_Test 上）。
///
/// 与 ApiWritePathNegativeTests 的分工：
/// 那个文件验证"该拒的拒得对"（401/403/404/422），这个文件验证"该成的成得了"（201/204），
/// 以及两条只有真写库才能验证的性质：库存真的增加、并发真的不超卖。
///
/// 为什么现在敢写：测试库可随时用 tools/create-test-db.ps1 重建（约 7 秒），
/// 所以允许跑脏、允许残留数据；用例内部只用 GUID 后缀的编码，彼此不依赖顺序。
///
/// 所有编码都带 GUID 后缀：写死 'MAT-001' 这种值，第二次跑就会撞唯一约束，
/// 变成"只有干净库能过"的假测试。
/// </summary>
public sealed class ApiWritePathSuccessTests(WmsApiFactory factory) : IClassFixture<WmsApiFactory>
{
    private const string MaterialsPath = "/api/master-data/materials";
    private const string ReceiptsPath = "/api/inbound/receipts";
    private const string RequisitionsPath = "/api/outbound/requisitions";

    /// <summary>一次给足权限，避免用例因为少一个 permission 而得到 403（那不是本文件要测的）。</summary>
    private static readonly string[] AllPermissions =
    [
        "masterdata.view",
        "masterdata.write",
        "inbound.view",
        "inbound.receive", "inbound.inspect", "inbound.putaway",
        "outbound.pick.claim", "outbound.pick.submit", "outbound.ship",
        "inventory.view"
    ];

    [Fact]
    public async Task 新建物料返回201_且列表能查到并字段一致()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var code = UniqueCode("MAT");
        const string name = "API 成功路径物料";
        const string unit = "KG";

        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = code,
            materialName = name,
            baseUnitCode = unit,
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = true,
            safetyStock = 5m
        });

        // 201 而不是 200：建了资源就该给 Location + 新 Id，调用方不用猜
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<CreatedId>();
        Assert.NotNull(created);
        Assert.True(created!.Id > 0);

        var rows = await client.GetFromJsonAsync<List<MaterialRow>>($"{MaterialsPath}?keyword={code}");
        var row = Assert.Single(rows!);

        Assert.Equal(created.Id, row.Id);
        Assert.Equal(code, row.MaterialCode);
        Assert.Equal(name, row.MaterialName);
        Assert.Equal(unit, row.BaseUnitCode);
        Assert.True(row.IsActive);
    }

    [Fact]
    public async Task 更新物料返回204_且再查已生效()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var code = UniqueCode("MAT");
        var created = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = code,
            materialName = "改名前",
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            isInspectionExempt = false,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var updated = await client.PutAsJsonAsync($"{MaterialsPath}/{id}", new
        {
            materialName = "改名后的物料",
            isInspectionExempt = true,
            safetyStock = 12m
        });

        // 204：改成功但没有新资源可返回，不该编一个 body 出来
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);

        var rows = await client.GetFromJsonAsync<List<MaterialRow>>($"{MaterialsPath}?keyword={code}");
        var row = Assert.Single(rows!);

        Assert.Equal("改名后的物料", row.MaterialName);
        Assert.True(row.IsInspectionExempt);
    }

    [Fact]
    public async Task 新建收货单返回201_且详情为待收货()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        var materialId = await CreateMaterialAsync(client, "收货单用例物料");
        var warehouseId = await ResolveWarehouseIdAsync(client);
        var supplierId = await ResolveSupplierIdAsync(client);
        var receiptNo = UniqueCode("RC");

        var response = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo,
            warehouseId,
            sourceType = 1,          // 采购收货
            supplierId,
            expectedArrivalDate = "2026-11-21",
            remark = "API 成功路径",
            lines = new[]
            {
                new { materialId, unitCode = "KG", expectedQuantity = 8m }
            }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var detail = await client.GetFromJsonAsync<ReceiptDetail>($"{ReceiptsPath}/{id}");

        Assert.NotNull(detail);
        Assert.Equal(1, detail!.Status);                 // 1 = 待收货
        Assert.Equal(8m, detail.TotalExpectedQty);
        var line = Assert.Single(detail.Lines);
        Assert.Equal(1, line.Status);                    // 行同样待收
        Assert.Equal(materialId, line.MaterialId);
    }

    [Fact]
    public async Task 入库全流程_库存净增等于收货量()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        // 非免检：这份数据要真的走一遍「点收 → 质检 → 上架」，
        // 免检物料没有待检余额，质检会被拒（T-A3-05）
        var materialId = await CreateMaterialAsync(client, "入库全流程物料", inspectionExempt: false);
        var warehouseId = await ResolveWarehouseIdAsync(client);
        var supplierId = await ResolveSupplierIdAsync(client);
        var targetLocationId = await ResolveStorageLocationIdAsync(client);

        const decimal quantity = 6m;
        var before = await OnHandAsync(client, materialId);

        var receiptNo = UniqueCode("RC");
        var created = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo,
            warehouseId,
            sourceType = 1,
            supplierId,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        // 点收：实收 = 应收，拒收 0
        var received = await client.PostAsJsonAsync($"{ReceiptsPath}/{id}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "API-B01"
        });
        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);

        var inspectStart = await client.PostAsync($"{ReceiptsPath}/{id}/lines/1/inspect-start", null);
        Assert.Equal(HttpStatusCode.NoContent, inspectStart.StatusCode);

        var inspected = await client.PostAsJsonAsync($"{ReceiptsPath}/{id}/lines/inspect", new
        {
            lineNumber = 1,
            qualifiedQuantity = quantity,
            unqualifiedQuantity = 0m
        });
        // 质检返回 200 + 摘要（合格量 / 不合格量 / 拒收单号），不再是 204
        Assert.Equal(HttpStatusCode.OK, inspected.StatusCode);

        var putaway = await client.PostAsync(
            $"{ReceiptsPath}/{id}/lines/1/putaway?targetLocationId={targetLocationId}",
            null);
        Assert.Equal(HttpStatusCode.NoContent, putaway.StatusCode);

        var detail = await client.GetFromJsonAsync<ReceiptDetail>($"{ReceiptsPath}/{id}");
        Assert.Equal(4, detail!.Status);                  // 4 = 已完成
        Assert.Equal(6, Assert.Single(detail.Lines).Status); // 6 = 已上架

        // 关键断言：上架是移库（写两条流水），总存量只能净增一次收货量。
        // 如果哪次改动只留了移入、漏了移出，这里会看到 +2 倍。
        var after = await OnHandAsync(client, materialId);
        Assert.Equal(before + quantity, after);
    }

    [Fact]
    public async Task 两个并发请求各要100_只有一个成功且不超卖()
    {
        var client = factory.CreateClientWithPermissions(AllPermissions);

        // 用全新物料造出确定的可用量：178，避免和别的用例抢库存
        var materialId = await CreateMaterialAsync(client, "并发压测物料");
        const decimal onHand = 178m;
        await CreateAndReceiveAsync(client, materialId, onHand);

        var warehouseId = await ResolveWarehouseIdAsync(client);

        var before = await StockOfAsync(client, materialId);
        Assert.Equal(onHand, before.OnHand);
        Assert.Equal(0m, before.Allocated);

        // 两个请求同时发起，各要 100：合计 200 > 可用 178，必须有一个被拒
        var first = client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo = UniqueCode("REQ"),
            warehouseId,
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 100m } }
        });

        var second = client.PostAsJsonAsync(RequisitionsPath, new
        {
            requisitionNo = UniqueCode("REQ"),
            warehouseId,
            lines = new[] { new { materialId, unitCode = "KG", requestedQuantity = 100m } }
        });

        var responses = await Task.WhenAll(first, second);
        var statuses = responses.Select(r => r.StatusCode).OrderBy(s => (int)s).ToArray();

        // 一个 201（抢到了）、一个 422（业务规则拦下）。
        // 422 而不是 500：并发冲突要翻译成"库存已被占用"，不是"系统坏了"。
        Assert.Equal(HttpStatusCode.Created, statuses[0]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, statuses[1]);

        // 最终占用必须≤现存，且正好是成功那一单的 100
        var after = await StockOfAsync(client, materialId);
        Assert.Equal(100m, after.Allocated);
        Assert.True(after.Allocated <= after.OnHand, $"占用 {after.Allocated} 超过现存 {after.OnHand}");
        Assert.Equal(onHand - 100m, after.Available);
    }

    // ── 辅助 ──────────────────────────────────────────

    private static string UniqueCode(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";

    private static async Task<long> CreateMaterialAsync(
        HttpClient client,
        string name,
        bool inspectionExempt = true)
    {
        var response = await client.PostAsJsonAsync(MaterialsPath, new
        {
            materialCode = UniqueCode("MAT"),
            materialName = name,
            baseUnitCode = "KG",
            isBatchManaged = false,
            isShelfLifeManaged = false,
            // 免检：点收后直接进「可用」；要走质检链路的用例传 false
            isInspectionExempt = inspectionExempt,
            safetyStock = 0m
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    /// <summary>建单 + 点收（不质检不上架）：免检物料在收货暂存位即成为可用库存。</summary>
    private static async Task CreateAndReceiveAsync(HttpClient client, long materialId, decimal quantity)
    {
        var warehouseId = await ResolveWarehouseIdAsync(client);
        var supplierId = await ResolveSupplierIdAsync(client);

        var created = await client.PostAsJsonAsync(ReceiptsPath, new
        {
            receiptNo = UniqueCode("RC"),
            warehouseId,
            sourceType = 1,
            supplierId,
            lines = new[] { new { materialId, unitCode = "KG", expectedQuantity = quantity } }
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<CreatedId>())!.Id;

        var received = await client.PostAsJsonAsync($"{ReceiptsPath}/{id}/lines/receive", new
        {
            lineNumber = 1,
            receivedQuantity = quantity,
            rejectedQuantity = 0m,
            batchNo = "API-FILL"
        });

        Assert.Equal(HttpStatusCode.NoContent, received.StatusCode);
    }

    private static async Task<long> ResolveWarehouseIdAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<List<WarehouseRow>>("/api/master-data/warehouses");

        // 只挑实体仓：在途虚拟仓不参与货位管理，往里收货会直接失败
        var warehouse = warehouses!.First(w => !w.IsVirtual);
        return warehouse.Id;
    }

    private static async Task<long> ResolveSupplierIdAsync(HttpClient client)
    {
        var partners = await client.GetFromJsonAsync<List<PartnerRow>>("/api/master-data/partners?partnerType=1");
        return partners!.First().Id;
    }

    /// <summary>
    /// 建一个专用上架货位（不限容量、允许混放）。
    ///
    /// 不能"随便挑一个存储区货位"：别的用例会建禁止混放/限容的货位，
    /// 挑中它就会串行失败（实测：并发上架用例挑到了禁止混放的货位）。
    /// </summary>
    private static async Task<long> ResolveStorageLocationIdAsync(HttpClient client)
    {
        var zones = await client.GetFromJsonAsync<List<ZoneRow>>("/api/master-data/zones");
        var storageZone = zones!.First(z => z.ZoneType == 2 && z.IsActive);

        var response = await client.PostAsJsonAsync("/api/master-data/locations", new
        {
            locationCode = UniqueCode("LOC"),
            zoneId = storageZone.Id,
            maxCapacity = 0m,
            isMixAllowed = true,
            pickSequence = 0
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedId>())!.Id;
    }

    /// <summary>某物料的现存合计（报表视图，只读）。</summary>
    private static async Task<decimal> OnHandAsync(HttpClient client, long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<OnHandRow>>("/api/reports/inventory-onhand");
        return rows!.Where(r => r.MaterialId == materialId).Sum(r => r.OnHand);
    }

    private static async Task<(decimal OnHand, decimal Allocated, decimal Available)> StockOfAsync(
        HttpClient client,
        long materialId)
    {
        var rows = await client.GetFromJsonAsync<List<BalanceRow>>(
            $"/api/inventory/balances?materialId={materialId}");

        var list = rows!;

        return (
            list.Sum(r => r.OnHand),
            list.Sum(r => r.Allocated),
            list.Sum(r => r.Available));
    }

    // ── 只读形状（只声明用到的字段） ──────────────────

    private sealed record CreatedId(long Id);

    private sealed record MaterialRow(
        long Id,
        string MaterialCode,
        string MaterialName,
        string BaseUnitCode,
        bool IsInspectionExempt,
        bool IsActive);

    private sealed record ReceiptDetail(
        long Id,
        byte Status,
        decimal TotalExpectedQty,
        IReadOnlyList<ReceiptLine> Lines);

    private sealed record ReceiptLine(int LineNumber, byte Status, long MaterialId);

    private sealed record WarehouseRow(long Id, string WarehouseCode, bool IsVirtual);

    private sealed record PartnerRow(long Id, byte PartnerType);

    private sealed record ZoneRow(long Id, byte ZoneType, bool IsActive);

    private sealed record LocationRow(long Id, long ZoneId);

    private sealed record OnHandRow(long MaterialId, long WarehouseId, decimal OnHand);

    private sealed record BalanceRow(decimal OnHand, decimal Allocated, decimal Available);
}
