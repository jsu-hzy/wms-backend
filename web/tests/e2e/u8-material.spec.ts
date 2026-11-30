import { test, expect, type Page } from '@playwright/test';

/**
 * 主数据表单：界面新建物料 → 列表可见 → 可编辑。
 *
 * 之前主数据只有只读列表，后端 17 个写接口空转；
 * 这条用例验证"界面真的能维护基础数据"，而不是只有接口能用。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('新建物料并在列表中可见', async ({ page }) => {
  await login(page);

  const code = `ZZ-UI-MAT-${Date.now()}`;

  await page.getByRole('button', { name: '新建物料' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建物料' });
  await expect(dialog).toBeVisible();

  await dialog.getByPlaceholder('如 MAT-005').fill(code);
  await dialog.getByPlaceholder('如 冷轧钢板').fill('E2E 测试物料');
  await dialog.getByPlaceholder('如 KG / PCS').fill('KG');

  // 打开免检：省掉质检环节，便于后续作业
  await dialog.locator('.el-form-item', { hasText: '免检' }).locator('.el-switch').click();

  await dialog.getByRole('button', { name: '保存' }).click();

  await expect(dialog).toBeHidden();

  // 用搜索框定位刚建的这条 —— 不能指望它出现在第一页：
  // 后端按「物料编码」升序返回，前端每页 20 条；累积到 20 条以上后，
  // ZZ- 开头的编码排在最后，会落到第二页（曾因此假失败）。
  await page.getByPlaceholder('物料编码或名称').fill(code);
  await page.getByRole('button', { name: '查询' }).click();

  const row = page.locator('tbody tr', { hasText: code }).first();
  await expect(row).toBeVisible();
  await expect(row.getByText('启用')).toBeVisible();

  // 编辑：改名后列表同步刷新
  await row.getByRole('button', { name: '编辑' }).click();
  const editDialog = page.locator('.el-dialog').filter({ hasText: '编辑物料' });
  await editDialog.getByPlaceholder('如 冷轧钢板').fill('E2E 测试物料（已改）');
  await editDialog.getByRole('button', { name: '保存' }).click();
  await expect(editDialog).toBeHidden();

  await expect(page.locator('tbody tr', { hasText: code }).first()).toContainText('已改');
});
