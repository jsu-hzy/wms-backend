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
  await page.getByPlaceholder('请输入用户名').fill('admin');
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

  // 6) 上架：必须选一个正式货位（收货暂存位不能再作为目标）
  const locations = await page.request.get('/api/master-data/locations', { headers });
  const locationRows = (await locations.json()) as { id: number; locationCode: string }[];
  const target = locationRows.find((loc) => loc.locationCode.startsWith('A-')) ?? locationRows[locationRows.length - 2];
  expect(target, '至少需要一个正式货位才能上架').toBeTruthy();

  await lineRow.getByRole('button', { name: '上架' }).click();
  const putawayDialog = page.locator('.el-dialog');
  await putawayDialog.locator('.el-select').click();
  await page.locator('.el-select-dropdown__item:visible', { hasText: target.locationCode }).first().click();
  await putawayDialog.getByRole('button', { name: '确定' }).click();

  await expect(lineStatus).toHaveText('已上架');

  // 7) 单据应自动完成（全部行终结）
  const detail = await page.request.get(`/api/inbound/receipts/${receiptId}`, { headers });
  expect(((await detail.json()) as { status: number }).status).toBe(4);

  // 8) 关键断言：总现存量净增加 = 收货数量（上架是移库，不应重复计数）
  const after = await totalOnHand(page, headers, materialId);
  expect(after).toBeCloseTo(before + quantity, 4);
});
