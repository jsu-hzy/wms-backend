import { test, expect, type Page } from '@playwright/test';
import { authHeaders, ensureStock } from './helpers';

/**
 * U5 要料单建单：界面建单 → 库存自动分配 → 拣货任务自动生成。
 *
 * 这条用例补的是"业务闭环"：之前建单只能调接口，
 * 仓管在界面上走不通「我要料 → 仓库分配 → 有人去拣」这条主线。
 *
 * 断言三件事：
 * 1. 建单成功，列表出现该单且状态为「已分配」；
 * 2. 拣货任务页自动多出一条同单号的任务；
 * 3. 单号唯一（用时间戳），不污染手工联调数据。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

test('界面建要料单：分配库存并自动生成拣货任务', async ({ page }) => {
  await login(page);

  // 出库用例会真的扣库存，先确保有货可分配
  const headers = await authHeaders(page);
  await ensureStock(page, headers, 10);

  const requisitionNo = `ZZ-UI-${Date.now()}`;

  await page.getByRole('menuitem', { name: '要料单' }).click();
  await expect(page).toHaveURL(/\/outbound\/requisitions/);

  await page.getByRole('button', { name: '新建要料单' }).click();

  const dialog = page.locator('.el-dialog').filter({ hasText: '新建要料单' });
  await expect(dialog).toBeVisible();

  // 单号：清空后填入本次的唯一单号
  const noInput = dialog.locator('input').first();
  await noInput.fill(requisitionNo);

  // 物料：明细行里的下拉（仓库下拉在前面，这里按容器精确定位）
  await dialog.locator('.wms-lines-editor .el-select').first().click();
  await page.locator('.el-select-dropdown__item:visible').first().click();

  // 数量：默认为 1，改成 3
  const quantityInput = dialog.locator('.wms-line .el-input-number input').first();
  await quantityInput.fill('3');
  await quantityInput.blur();

  await dialog.getByRole('button', { name: '提交并分配' }).click();

  // 弹窗关闭 = 提交成功（失败会保留弹窗并提示原因）
  await expect(dialog).toBeHidden();

  // 1) 列表出现该单，状态为已分配
  const row = page.locator('tbody tr', { hasText: requisitionNo }).first();
  await expect(row).toBeVisible();
  await expect(row.locator('.el-tag').last()).toHaveText('已分配');

  // 2) 拣货任务页自动生成了对应任务
  await page.getByRole('menuitem', { name: '拣货任务' }).click();
  await expect(page).toHaveURL(/\/outbound\/pick-tasks/);
  await expect(page.locator('tbody tr', { hasText: requisitionNo }).first()).toBeVisible();

  // 3) 用完必须释放占用。
  //    这条单不会被拣货，若不释放，每跑一轮就永久锁死 3 个可用库存；
  //    几十轮之后其它用例集体 422「可用库存不足」（本项目真实发生过：
  //    可用 6 / 已分配 161，u3、u5 同时挂掉）。
  //    单据是界面建的，没有直接返回 Id，这里按单号从列表里取。
  const list = await page.request.get('/api/outbound/requisitions?take=200', { headers });
  const created = ((await list.json()) as { id: number; requisitionNo: string }[])
    .find((item) => item.requisitionNo === requisitionNo);

  expect(created, `未找到刚建的要料单 ${requisitionNo}`).toBeTruthy();

  const released = await page.request.post(`/api/outbound/requisitions/${created!.id}/release`, {
    headers
  });
  expect(released.status(), await released.text()).toBe(204);
});
