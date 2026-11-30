import { test, expect, type Page } from '@playwright/test';

/**
 * 盘点单：建计划（打快照）→ 录实盘 → 过账 → 对账仍一致。
 *
 * 断言重点：
 * 1. 建计划后**立即跳转详情**并带出快照行（不是空白页）；
 * 2. 过账后计划状态变「已完成」，且对账为 0（余额与流水同步修正）；
 * 3. 防护：对"已分配满"的余额盘亏会被后端拒绝 —— 测试必须挑有未分配余量的行。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

async function authHeaders(page: Page): Promise<Record<string, string>> {
  return page.evaluate(() => ({ Authorization: `Bearer ${localStorage.getItem('wms.token') ?? ''}` }));
}

test('盘点单：建计划 → 录实盘 → 过账，计划完成且对账一致', async ({ page }) => {
  await login(page);
  const headers = await authHeaders(page);

  const planNo = `ST-E2E-${Date.now()}`;

  // 1) 界面建计划（会按当前账面打快照并跳转详情）
  await page.getByRole('menuitem', { name: '盘点计划' }).click();
  await expect(page).toHaveURL(/\/inventory\/stocktake/);
  await page.getByRole('button', { name: '新建盘点计划' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建盘点计划' });
  await dialog.locator('input').first().fill(planNo);
  await dialog.getByRole('button', { name: '生成快照' }).click();

  await expect(page).toHaveURL(/\/inventory\/stocktake\/\d+/);
  const planId = Number(page.url().split('/').pop());

  // 详情页应带出快照行
  const rows = page.locator('tbody tr');
  await expect(rows.first()).toBeVisible();

  // 2) 开始盘点
  await page.getByRole('button', { name: '开始盘点' }).click();
  await expect(page.getByText('进行中')).toBeVisible();

  // 3) 全量录数：挑一条有未分配余量的行做盘亏，其余用接口按账面写入
  const balances = await page.request.get('/api/inventory/balances?warehouseId=1', { headers });
  const balanceRows = (await balances.json()) as { id: number; onHand: number; allocated: number }[];
  const target = balanceRows.find((row) => row.onHand - row.allocated >= 1);
  expect(target, '需要一条有未分配余量的库存行').toBeTruthy();

  const detail = await page.request.get(`/api/inventory/stocktake/plans/${planId}`, { headers });
  const plan = (await detail.json()) as {
    tasks: { lines: { id: number; balanceId: number | null; bookQuantity: number }[] }[];
  };
  const allLines = plan.tasks.flatMap((task) => task.lines);

  for (const line of allLines) {
    const countedQuantity = line.balanceId === target!.id ? line.bookQuantity - 1 : line.bookQuantity;
    const response = await page.request.post(`/api/inventory/stocktake/plans/${planId}/count`, {
      headers,
      data: { lineId: line.id, countedQuantity }
    });
    expect(response.status(), await response.text()).toBe(204);
  }

  // 4) 界面过账（刷新后按钮出现）
  await page.reload();
  await page.getByRole('button', { name: '提交过账' }).click();
  await page.getByRole('button', { name: '确认过账' }).click();

  await expect(page.locator('.el-alert').first()).toContainText('盘亏');
  await expect(page.getByText('已完成')).toBeVisible();

  // 5) 对账仍为 0：盘亏同时修正了余额与流水
  const reconcile = await page.request.get('/api/inventory/reconcile', { headers });
  expect(((await reconcile.json()) as { mismatchCount: number }).mismatchCount).toBe(0);
});
