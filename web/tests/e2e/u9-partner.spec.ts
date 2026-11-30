import { test, expect, type Page } from '@playwright/test';

/**
 * 主数据表单：界面新建往来单位 → 列表可见 → 可编辑。
 *
 * 与 u8（物料）同一套范式：先建后改，两步都断言列表真的刷新了 ——
 * 提交成功但列表不更新，是这类表单最常见的失败方式。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('新建往来单位并在列表中可见', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '往来单位' }).click();
  await expect(page).toHaveURL(/\/master-data\/partners/);

  const code = `ZZ-UI-SUP-${Date.now()}`;

  await page.getByRole('button', { name: '新建往来单位' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建往来单位' });
  await expect(dialog).toBeVisible();

  await dialog.getByPlaceholder('如 SUP-005').fill(code);
  await dialog.getByPlaceholder('如 长沙钢铁有限公司').fill('E2E 测试供应商');
  await dialog.getByPlaceholder('可不填，最多 50 字').fill('张三');

  // 角色默认「供应商」，这里显式点一次确认绑定生效。
  // 注意不能点 getByRole('radio')：Element Plus 把原生 input 藏起来了，
  // 点不可见的 input 会一直重试到超时；要点它的 label 容器。
  await dialog.locator('.el-radio', { hasText: '供应商' }).click();

  await dialog.getByRole('button', { name: '保存' }).click();

  await expect(dialog).toBeHidden();

  // 列表里能找到这条
  const row = page.locator('tbody tr', { hasText: code }).first();
  await expect(row).toBeVisible();

  // 角色列用 tag 断言：直接 getByText('供应商') 会同时命中名称里的“…供应商”（strict mode 报错）
  await expect(row.locator('.el-tag').first()).toHaveText('供应商');
  await expect(row).toContainText('张三');

  // 编辑：改名后列表同步刷新
  await row.getByRole('button', { name: '编辑' }).click();
  const editDialog = page.locator('.el-dialog').filter({ hasText: '编辑往来单位' });
  await expect(editDialog).toBeVisible();

  // 编码在编辑态应被禁用（不可改主键类字段）
  await expect(editDialog.getByPlaceholder('如 SUP-005')).toBeDisabled();

  await editDialog.getByPlaceholder('如 长沙钢铁有限公司').fill('E2E 测试供应商（已改）');
  await editDialog.getByRole('button', { name: '保存' }).click();
  await expect(editDialog).toBeHidden();

  await expect(page.locator('tbody tr', { hasText: code }).first()).toContainText('已改');
});
