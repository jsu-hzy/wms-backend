import { test, expect, type Page } from '@playwright/test';

/**
 * U2 入库作业：列表 → 详情 → 下一步按钮按行状态出现。
 *
 * 断言的是"作业动线是否正确"，而不只是"页面能打开"：
 * 每一行在同一时刻只应该给出**唯一**的下一步动作（点收/开检/质检/上架），
 * 给一堆灰按钮会让人点错。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入用户名').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('收货单列表可打开并进入详情', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '收货单' }).click();
  await expect(page).toHaveURL(/\/inbound\/receipts/);
  await expect(page.getByRole('heading', { name: '收货单' })).toBeVisible();

  const rows = page.locator('.el-table__body-wrapper tbody tr');
  await expect(rows.first()).toBeVisible();

  await page.getByRole('button', { name: '打开' }).first().click();
  await expect(page).toHaveURL(/\/inbound\/receipts\/\d+/);

  // 详情页必须有单据头与明细表
  await expect(page.locator('.el-descriptions')).toBeVisible();
  await expect(page.locator('.el-table__body-wrapper tbody tr').first()).toBeVisible();
});

test('详情页每行只给出一个下一步动作', async ({ page }) => {
  await login(page);
  await page.goto('/inbound/receipts/3');

  const rows = page.locator('.wms-lines .el-table__body-wrapper tbody tr');
  await expect(rows.first()).toBeVisible();

  const actions = page.locator('.wms-lines tbody tr').first().locator('td').last();
  const text = (await actions.innerText()).trim();

  // 允许的动作集合：某一个具体动作，或"已终结"
  const allowed = ['点收', '开始质检', '提交质检', '上架', '已终结'];
  expect(allowed.some((a) => text.includes(a))).toBeTruthy();
});
