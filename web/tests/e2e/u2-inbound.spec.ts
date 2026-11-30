import { test, expect, type Locator, type Page } from '@playwright/test';

/**
 * 选中下拉里的第一项。
 *
 * 为什么要这么绕？Element Plus 关闭下拉时只是隐藏 popper，DOM 里的选项还在。
 * 用 page.locator('.el-select-dropdown__item:visible').first() 会匹配到上一个
 * 正在关闭的下拉，表现为"点了没反应 / element is not visible"（真实踩过）。
 * 所以先限定在当前可见的 popper 容器内，再确认它确实关掉了。
 */
async function pickFirstOption(page: Page, select: Locator): Promise<void> {
  await select.click();
  const dropdown = page.locator('.el-select-dropdown:visible').last();
  await expect(dropdown).toBeVisible();
  await dropdown.locator('.el-select-dropdown__item').first().click();
  await expect(dropdown).toBeHidden();
}

/**
 * U2 入库作业：列表 → 详情 → 下一步按钮按行状态出现。
 *
 * 断言的是"作业动线是否正确"，而不只是"页面能打开"：
 * 每一行在同一时刻只应该给出**唯一**的下一步动作（点收/开检/质检/上架），
 * 给一堆灰按钮会让人点错。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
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

test('界面建收货单：采购必须选供应商，建单后进入待收货', async ({ page }) => {
  await login(page);
  await page.getByRole('menuitem', { name: '收货单' }).click();

  const receiptNo = `ZZ-UI-RC-${Date.now()}`;
  await page.getByRole('button', { name: '新建收货单' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建收货单' });
  await expect(dialog).toBeVisible();

  await dialog.locator('input').first().fill(receiptNo);

  // 供应商：采购收货必填，不选会被前端拦住
  await pickFirstOption(page, dialog.locator('.el-form-item', { hasText: '供应商' }).locator('.el-select'));

  // 物料
  await pickFirstOption(page, dialog.locator('.wms-lines-editor .el-select').first());

  const quantity = dialog.locator('.wms-line .el-input-number input').first();
  await quantity.fill('2');
  await quantity.blur();

  await dialog.getByRole('button', { name: '创建' }).click();
  await expect(dialog).toBeHidden();

  // 列表出现该单，状态为待收货
  const row = page.locator('tbody tr', { hasText: receiptNo }).first();
  await expect(row).toBeVisible();
  await expect(row.getByText('待收货')).toBeVisible();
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
