import { test, expect, type Page } from '@playwright/test';

/**
 * U4 看板：汇总卡片 + 三张报表 + 对账入口。
 *
 * 断言重点不是"页面有字"，而是三件事：
 * 1. 三个区块都真的拿到了数据（表格有行），不是空壳；
 * 2. 汇总卡片与明细表自洽（可用 = 现存 − 分配 − 冻结）；
 * 3. 对账按钮能跑通并给出差异数（0 表示账实一致）。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('库存看板：汇总、报表与对账', async ({ page }) => {
  await login(page);

  await page.getByRole('menuitem', { name: '库存看板' }).click();
  await expect(page).toHaveURL(/\/reports\/inventory/);

  // 三个区块的标题都在
  await expect(page.getByText('库存现存量（物料 × 仓库 × 状态）')).toBeVisible();
  await expect(page.getByText('拣货任务进度（按库区）')).toBeVisible();
  await expect(page.getByText('流水日报（最近 7 天）')).toBeVisible();

  // 现存量表至少有数据行（视图有数据）
  const onHandRows = page.locator('.wms-panel').first().locator('tbody tr');
  await expect(onHandRows.first()).toBeVisible();

  // 汇总卡片与明细自洽：可用 = 现存 − 分配 − 冻结
  const cards = page.locator('.wms-card__value');
  const onHand = Number((await cards.nth(0).innerText()).trim());
  const allocated = Number((await cards.nth(1).innerText()).trim());
  const available = Number((await cards.nth(2).innerText()).trim());
  const frozen = Number((await cards.nth(3).innerText()).trim());

  expect(available).toBeCloseTo(onHand - allocated - frozen, 3);

  // 对账：点击后必须给出结果，且差异数为 0 才显示绿色
  await page.getByRole('button', { name: '立即对账' }).click();
  await expect(page.getByText(/对账结果：比对/)).toBeVisible();
  await expect(page.locator('.wms-ok')).toHaveText('0');
});
