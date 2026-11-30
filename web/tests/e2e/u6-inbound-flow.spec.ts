import { test, expect, type Page } from '@playwright/test';

/**
 * 入库全流程 E2E：建单 → 点收 → 质检 → 上架 → 单据完成 + 库存增加。
 *
 * 为什么必须跑通这条？
 * 入库是唯一会「在收货暂存位建库存、再移库到正式货位」的链路，
 * 上架要写两条流水（移出 -N / 移入 +N）。只要中间任何一步编排错了，
 * 账面上就会出现"暂存位有货、正式位也有货"的重复计数，而界面上看不出来。
 *
 * 测试数据：ZZ-E2E-RC-<时间戳>，每次新建，避免与手工联调数据混淆。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

async function totalOnHand(
  page: Page,
  headers: Record<string, string>,
  materialId: number
): Promise<number> {
  const response = await page.request.get('/api/reports/inventory-onhand', { headers });
  const rows = (await response.json()) as { materialId: number; onHand: number }[];
  return rows.filter((row) => row.materialId === materialId).reduce((sum, row) => sum + row.onHand, 0);
}

test('入库全流程：点收 → 质检 → 上架，单据完成且库存落到正式货位', async ({ page }) => {
  await login(page);

  const headers = await page.evaluate(() => ({
    Authorization: `Bearer ${localStorage.getItem('wms.token') ?? ''}`
  }));

  const receiptNo = `ZZ-E2E-RC-${Date.now()}`;
  const quantity = 4;

  // 必须用「需检物料」：免检物料没有待检余额，质检会被后端拒绝（T-A3-05），
  // 而这条用例要验证的正是「点收 → 质检 → 上架」这条链路
  const materialCode = `ZZ-E2E-MAT-${Date.now()}`;
  const material = await page.request.post('/api/master-data/materials', {
    headers,
    data: {
      materialCode,
      materialName: 'E2E 入库物料（需检）',
      baseUnitCode: 'KG',
      isBatchManaged: false,
      isShelfLifeManaged: false,
      isInspectionExempt: false,
      safetyStock: 0
    }
  });
  expect(material.status(), await material.text()).toBe(201);
  const materialId = ((await material.json()) as { id: number }).id;

  const before = await totalOnHand(page, headers, materialId);

  // 1) 建单（采购收货，供应商 1）
  const created = await page.request.post('/api/inbound/receipts', {
    headers,
    data: {
      receiptNo,
      warehouseId: 1,
      sourceType: 1,
      supplierId: 1,
      lines: [{ materialId, unitCode: 'KG', expectedQuantity: quantity }]
    }
  });
  expect(created.status(), await created.text()).toBe(201);
  const receiptId = ((await created.json()) as { id: number }).id;

  // 2) 列表 → 详情
  await page.getByRole('menuitem', { name: '收货单' }).click();
  const listRow = page.locator('tbody tr', { hasText: receiptNo }).first();
  await expect(listRow).toBeVisible();
  await listRow.getByRole('button', { name: '打开' }).click();
  await expect(page).toHaveURL(new RegExp(`/inbound/receipts/${receiptId}`));

  const lineRow = page.locator('.wms-lines tbody tr').first();
  const lineStatus = lineRow.locator('.el-tag');

  // 3) 点收（默认实收=应收，拒收 0）
  await lineRow.getByRole('button', { name: '点收' }).click();
  await page.locator('.el-dialog').getByRole('button', { name: '确定' }).click();
  await expect(lineStatus).toHaveText('已收');

  // 4) 开始质检
  await lineRow.getByRole('button', { name: '开始质检' }).click();
  await expect(lineStatus).toHaveText('质检中');

  // 5) 提交质检（默认合格=实收-拒收）
  await lineRow.getByRole('button', { name: '提交质检' }).click();
  await page.locator('.el-dialog').getByRole('button', { name: '确定' }).click();
  await expect(lineStatus).toHaveText('合格');

  // 6) 上架：新建一个「不限容量」的临时货位。
  //    不能再用固定的 A-01-01-01：它上限 1000 件，E2E 每轮都往里堆，
  //    容量校验生效后会有一天突然 422（本次实测已占用 797）。
  const zonesResponse = await page.request.get('/api/master-data/zones', { headers });
  const zones = (await zonesResponse.json()) as { id: number; zoneType: number; isActive: boolean }[];
  const storageZone = zones.find((zone) => zone.zoneType === 2 && zone.isActive);
  expect(storageZone, '需要一个启用的存储区才能建货位').toBeTruthy();

  const locationCode = `ZZ-E2E-LOC-${Date.now()}`;
  const createdLocation = await page.request.post('/api/master-data/locations', {
    headers,
    data: {
      locationCode,
      zoneId: storageZone!.id,
      maxCapacity: 0,       // 0 = 不限
      isMixAllowed: true,
      pickSequence: 0
    }
  });
  expect(createdLocation.status(), await createdLocation.text()).toBe(201);

  // 上架弹窗里的货位列表是进页面时加载一次的，新货位不会自动出现 ——
  // 刷新一次让它重新拉取（顺带验证弹窗数据来自接口而不是前端硬编码）
  await page.reload();
  await expect(page.locator('tbody tr').first()).toBeVisible();

  await lineRow.getByRole('button', { name: '上架' }).click();
  const putawayDialog = page.locator('.el-dialog');
  await putawayDialog.locator('.el-select').click();
  await page.locator('.el-select-dropdown__item:visible', { hasText: locationCode }).first().click();
  await putawayDialog.getByRole('button', { name: '确定' }).click();

  await expect(lineStatus).toHaveText('已上架');

  // 7) 单据应自动完成（全部行终结）
  const detail = await page.request.get(`/api/inbound/receipts/${receiptId}`, { headers });
  expect(((await detail.json()) as { status: number }).status).toBe(4);

  // 8) 关键断言：总现存量净增加 = 收货数量（上架是移库，不应重复计数）
  const after = await totalOnHand(page, headers, materialId);
  expect(after).toBeCloseTo(before + quantity, 4);
});
