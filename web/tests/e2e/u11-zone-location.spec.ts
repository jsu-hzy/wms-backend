import { test, expect, type Locator, type Page } from '@playwright/test';

/**
 * 库区与货位：界面新建库区 → 再新建货位（层级联动）→ 两者都可见。
 *
 * 断言重点：
 * 1. 货位的所属库区下拉必须按"先选仓库"过滤，且能选到刚建的库区；
 * 2. 库区类型不只是分类 —— 建完要能看到「存储区」而非数字；
 * 3. 两个编码上限不同（库区 16、货位 32），所以都用短编码，别拼完整时间戳。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

/**
 * 在指定下拉里按文本选中一项。
 * 必须限定"当前可见的 popper"，否则会命中上一个正在关闭的下拉（u2 踩过）。
 */
async function pickOption(page: Page, select: Locator, text: string): Promise<void> {
  await select.click();
  const dropdown = page.locator('.el-select-dropdown:visible').last();
  await expect(dropdown).toBeVisible();
  await dropdown.locator('.el-select-dropdown__item', { hasText: text }).first().click();
  await expect(dropdown).toBeHidden();
}

test('新建库区后再新建货位，两者在列表可见', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '仓库库区' }).click();
  await expect(page).toHaveURL(/\/master-data\/warehouses/);

  // 编码上限：库区 16 字、货位 32 字。用短码避免超长被 422 拦下
  const stamp = Date.now().toString().slice(-8);
  const zoneCode = `ZZZ${stamp}`;
  const locationCode = `ZZL${stamp}`;

  // ── 1) 新建库区 ────────────────────────────────
  await page.getByRole('tab', { name: '库区' }).click();
  await page.getByRole('button', { name: '新建库区' }).click();

  const zoneDialog = page.locator('.el-dialog').filter({ hasText: '新建库区' });
  await expect(zoneDialog).toBeVisible();

  await zoneDialog.getByPlaceholder('如 Z-A，最多 16 字').fill(zoneCode);
  await zoneDialog.getByPlaceholder('如 A 区存储，最多 64 字').fill('E2E 测试库区');

  // 所属仓库默认取第一个实体仓；类型默认存储区（2），无需改动
  await zoneDialog.getByRole('button', { name: '保存' }).click();
  await expect(zoneDialog).toBeHidden();

  const zoneRow = page.locator('tbody tr', { hasText: zoneCode }).first();
  await expect(zoneRow).toBeVisible();
  await expect(zoneRow).toContainText('存储区');

  // ── 2) 新建货位（选到刚建的库区）────────────────
  await page.getByRole('tab', { name: '货位' }).click();
  await page.getByRole('button', { name: '新建货位' }).click();

  const locationDialog = page.locator('.el-dialog').filter({ hasText: '新建货位' });
  await expect(locationDialog).toBeVisible();

  await locationDialog.getByPlaceholder('如 A-01-01-01，最多 32 字').fill(locationCode);

  // 所属库区：下拉里应该能看到刚建的库区（同仓库下）
  const zoneSelect = locationDialog
    .locator('.el-form-item', { hasText: '所属库区' })
    .locator('.el-select');
  await pickOption(page, zoneSelect, zoneCode);

  await locationDialog.getByRole('button', { name: '保存' }).click();
  await expect(locationDialog).toBeHidden();

  // ── 3) 货位列表可见，且能看出归属的库区 ──────────
  const locationRow = page.locator('tbody tr', { hasText: locationCode }).first();
  await expect(locationRow).toBeVisible();
  await expect(locationRow).toContainText(zoneCode);

  // 刷新页面后依然存在（确认落库而不是只在前端内存里）
  await page.reload();
  await page.getByRole('menuitem', { name: '仓库库区' }).click();
  await page.getByRole('tab', { name: '货位' }).click();
  await expect(page.locator('tbody tr', { hasText: locationCode }).first()).toBeVisible();
});
