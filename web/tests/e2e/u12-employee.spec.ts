import { test, expect, type Page } from '@playwright/test';

/**
 * 员工：新建 → 勾选可作业库区并保存 → 列表可见。
 *
 * 断言重点：
 * 1. 新建后「可作业库区」应显示"未绑定（领不到拣货任务）"，而不是留空 ——
 *    空着会让人以为只是没显示，实际是该员工一条任务都领不到；
 * 2. 库区绑定是整体替换：勾选保存后列表要出现库区标签；
 * 3. 刷新后仍在（确认落库，不是前端内存）。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('新建员工并绑定可作业库区', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '员工' }).click();
  await expect(page).toHaveURL(/\/master-data\/employees/);

  // 工号上限 32 字，用短码
  const employeeNo = `ZZE${Date.now().toString().slice(-8)}`;

  // ── 1) 新建员工 ────────────────────────────────
  await page.getByRole('button', { name: '新建员工' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建员工' });
  await expect(dialog).toBeVisible();

  await dialog.getByPlaceholder('如 E0001，最多 32 字').fill(employeeNo);
  await dialog.getByPlaceholder('如 张三，最多 50 字').fill('E2E 测试员工');

  await dialog.getByRole('button', { name: '保存' }).click();
  await expect(dialog).toBeHidden();

  const row = page.locator('tbody tr', { hasText: employeeNo }).first();
  await expect(row).toBeVisible();
  await expect(row).toContainText('未绑定');

  // ── 2) 绑定可作业库区 ──────────────────────────
  await row.getByRole('button', { name: '可作业库区' }).click();

  const zoneDialog = page.locator('.el-dialog').filter({ hasText: '可作业库区' });
  await expect(zoneDialog).toBeVisible();

  // 按仓库分组展示：先确认至少有一组，再勾第一个库区
  await expect(zoneDialog.locator('.wms-zone-group').first()).toBeVisible();

  const firstZone = zoneDialog.locator('.el-checkbox').first();
  const zoneText = (await firstZone.innerText()).trim();
  await firstZone.click();

  await zoneDialog.getByRole('button', { name: '保存' }).click();
  await expect(zoneDialog).toBeHidden();

  // ── 3) 列表出现库区标签，且不再是"未绑定" ────────
  const bound = page.locator('tbody tr', { hasText: employeeNo }).first();
  await expect(bound).not.toContainText('未绑定');
  await expect(bound.locator('.el-tag').first()).toBeVisible();

  // 库区标签形如 WH-01/Z-A：取库区编码片段做一次文本校验
  const zoneCode = zoneText.split('（')[0].trim();
  await expect(bound).toContainText(zoneCode);

  // ── 4) 刷新后仍在 ──────────────────────────────
  await page.reload();
  await page.getByRole('menuitem', { name: '员工' }).click();
  await expect(page.locator('tbody tr', { hasText: employeeNo }).first()).toContainText(zoneCode);
});
