import { test, expect, type Page } from '@playwright/test';

/**
 * 盘点：录入实盘差异 → 过账 → 对账仍一致。
 *
 * 为什么这条必须测？
 * 盘点是唯一"绕过收发货、直接改现存量"的操作。写错了不会有人报错，
 * 只会表现为某天库存对不上。所以断言两层：
 * 1. 界面显示盘亏并过账成功；
 * 2. 过账后对账仍然是 0 差异（余额与流水同步被修正）。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入用户名').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('库存盘点：录差异并过账，对账保持一致', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '库存盘点' }).click();
  await expect(page).toHaveURL(/\/inventory\/stocktake/);

  const rows = page.locator('tbody tr');
  await expect(rows.first()).toBeVisible();

  // 必须挑「现存 - 已分配 >= 1」的行：
  // 后端会拒绝"盘亏后现存量小于已分配"的情况（那意味着有单据占着不存在的货），
  // 这是真实防护，不应该被测试绕过 —— 所以选一行有未分配余量的。
  const count = await rows.count();
  let target = -1;
  for (let i = 0; i < count; i++) {
    const cells = rows.nth(i).locator('td');
    const onHand = Number(await cells.nth(4).innerText());
    const allocated = Number(await cells.nth(5).innerText());
    if (onHand - allocated >= 1) {
      target = i;
      break;
    }
  }
  expect(
    target,
    '需要一条有未分配余量的库存行；当前数据全被要料单占满，请先释放占用再跑'
  ).toBeGreaterThanOrEqual(0);

  const row = rows.nth(target);
  const input = row.locator('.el-input-number input');
  const book = Number(await input.inputValue());

  await input.fill(String(book - 1));
  await input.blur();

  // 差异列应显示 -1.0000（盘亏）
  await expect(row).toContainText('-1.0000');

  await page.getByRole('button', { name: /提交过账/ }).click();
  await page.getByRole('button', { name: '确认过账' }).click();

  await expect(page.locator('.el-alert')).toContainText('盘亏');

  // 过账后对账仍然必须为 0：盘亏同时改了余额与流水
  const headers = await page.evaluate(() => ({
    Authorization: `Bearer ${localStorage.getItem('wms.token') ?? ''}`
  }));
  const reconcile = await page.request.get('/api/inventory/reconcile', { headers });
  expect(reconcile.status()).toBe(200);
  expect(((await reconcile.json()) as { mismatchCount: number }).mismatchCount).toBe(0);
});
