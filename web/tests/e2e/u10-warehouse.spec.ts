import { test, expect, type Page } from '@playwright/test';

/**
 * 主数据表单：界面新建仓库 → 列表可见 → 编辑改名 → 停用/启用。
 *
 * 与 u8（物料）、u9（往来单位）同一套范式。
 * 额外验证两件事：
 * 1. 新建时类型固定为「实体仓」——在途仓不开放勾选，否则总库存会把在途算两遍；
 * 2. 停用走 PATCH /active 而不是删除（主数据只停用不删除）。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('新建仓库并在列表中可见', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '仓库库区' }).click();
  await expect(page).toHaveURL(/\/master-data\/warehouses/);

  // 仓库编码上限 16 字（CreateWarehouseRequestValidator），
  // 不能像物料那样拼完整时间戳 —— 之前写成 ZZ-UI-WH-<13位时间戳> 有 23 字，被 422 拦下
  const code = `ZZWH${Date.now().toString().slice(-8)}`;

  await page.getByRole('button', { name: '新建仓库' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建仓库' });
  await expect(dialog).toBeVisible();

  // 弹窗里不应出现在途仓开关：类型固定为实体仓
  await expect(dialog.locator('.el-switch')).toHaveCount(0);

  await dialog.getByPlaceholder('如 WH-02，最多 16 字').fill(code);
  await dialog.getByPlaceholder('如 二号成品仓，最多 64 字').fill('E2E 测试仓');

  await dialog.getByRole('button', { name: '保存' }).click();
  await expect(dialog).toBeHidden();

  // 列表里能找到这条，且类型是实体仓、状态启用
  const row = page.locator('tbody tr', { hasText: code }).first();
  await expect(row).toBeVisible();
  await expect(row.locator('.el-tag').first()).toHaveText('实体仓');
  await expect(row.locator('.el-tag').nth(1)).toHaveText('启用');

  // 编辑：名称可改，编码禁用
  await row.getByRole('button', { name: '编辑' }).click();
  const editDialog = page.locator('.el-dialog').filter({ hasText: '编辑仓库' });
  await expect(editDialog).toBeVisible();
  await expect(editDialog.getByPlaceholder('如 WH-02，最多 16 字')).toBeDisabled();

  await editDialog.getByPlaceholder('如 二号成品仓，最多 64 字').fill('E2E 测试仓（已改）');
  await editDialog.getByRole('button', { name: '保存' }).click();
  await expect(editDialog).toBeHidden();
  await expect(page.locator('tbody tr', { hasText: code }).first()).toContainText('已改');

  // 停用：走 PATCH /active，行仍在（不是删除）
  await page.locator('tbody tr', { hasText: code }).first().getByRole('button', { name: '停用' }).click();
  await page.getByRole('button', { name: '确认停用' }).click();

  const stopped = page.locator('tbody tr', { hasText: code }).first();
  await expect(stopped.locator('.el-tag').nth(1)).toHaveText('停用');
});
