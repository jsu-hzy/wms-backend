import { test, expect, type Page, type APIRequestContext } from '@playwright/test';
import { ensureStock } from './helpers';

/**
 * U3 拣货动线：建要料单 → 领取 → 开始拣货 → 扫码 → 提交 → 库存确实减少。
 *
 * 为什么这条用例最重要？
 * 它是全系统唯一"点两下就改库存"的界面。动线错了不是显示问题，是账实不符。
 * 所以断言分两层：
 *   1. 界面状态推进正确（待领取 → 待拣货 → 拣货中 → 待发货）
 *   2. 后端现存量在提交后真的减少了 5（不是"看起来成功"）
 *
 * 测试数据：每次用 ZZ-E2E-<时间戳> 建一张要料单，避免与手工联调数据互相干扰。
 */

/**
 * 用接口查任务状态，而不是读表格里的标签文字。
 *
 * 原因：表格在每次操作后都会整表重载，读 DOM 文字对时序很敏感
 * （全套跑时偶发失败，单独跑却通过）。状态推进是否发生，接口是唯一权威。
 * 界面上的点击仍然是真实路径，只是断言换成读数据。
 */
async function taskStatusOf(
  page: Page,
  headers: Record<string, string>,
  requisitionNo: string
): Promise<number | undefined> {
  const response = await page.request.get('/api/outbound/pick-tasks', { headers });
  const tasks = (await response.json()) as { status: number; requisitionNo: string }[];
  return tasks.find((task) => task.requisitionNo === requisitionNo)?.status;
}

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

function authHeaders(page: Page): Promise<Record<string, string>> {
  // token 存在 localStorage（键名与 http.ts 的 TOKEN_KEY 一致）
  return page.evaluate(() => ({ Authorization: `Bearer ${localStorage.getItem('wms.token') ?? ''}` }));
}

async function onHandOfMaterial1(request: APIRequestContext, headers: Record<string, string>): Promise<number> {
  const response = await request.get('/api/reports/inventory-onhand', { headers });
  const rows = (await response.json()) as { materialId: number; warehouseId: number; onHand: number }[];
  return rows
    .filter((row) => row.materialId === 1 && row.warehouseId === 1)
    .reduce((sum, row) => sum + row.onHand, 0);
}

test('拣货全流程：领取 → 开始 → 扫码 → 提交，库存同步扣减', async ({ page }) => {
  await login(page);
  const headers = await authHeaders(page);

  // 拣货会真的扣库存，跑多轮会耗尽；先补货保证可重复
  await ensureStock(page, headers, 10);

  const requisitionNo = `ZZ-E2E-${Date.now()}`;
  const quantity = 5;

  const before = await onHandOfMaterial1(page.request, headers);

  // 1) 建要料单（后端会自动分配库存并生成拣货任务）
  const created = await page.request.post('/api/outbound/requisitions', {
    headers,
    data: {
      requisitionNo,
      warehouseId: 1,
      requesterDept: 'E2E',
      lines: [{ materialId: 1, unitCode: 'KG', requestedQuantity: quantity }]
    }
  });
  expect(created.status(), await created.text()).toBe(201);
  const requisitionId = ((await created.json()) as { id: number }).id;

  // 2) 打开拣货任务页，定位到刚生成的任务
  await page.getByRole('menuitem', { name: '拣货任务' }).click();
  await expect(page).toHaveURL(/\/outbound\/pick-tasks/);

  const row = page.locator('tbody tr', { hasText: requisitionNo }).first();
  await expect(row).toBeVisible();

  // 3) 领取：待领取(1) → 待拣货(2)
  await row.getByRole('button', { name: '领取' }).click();

  // 确认框必须按标题限定：页面上可能残留上一轮已关闭的对话框，
  // 裸 getByRole('确定') 点到隐藏的那个，就会"点了但什么也没发生"（全量跑时偶发）
  const claimDialog = page.locator('.el-dialog').filter({ hasText: '领取任务' });
  await expect(claimDialog).toBeVisible();
  await claimDialog.getByRole('button', { name: '确定' }).click();
  await expect(claimDialog).toBeHidden();

  await expect.poll(() => taskStatusOf(page, headers, requisitionNo)).toBe(2);

  // 4) 开始拣货：待拣货(2) → 拣货中(3)
  await row.getByRole('button', { name: '开始拣货' }).click();
  await expect.poll(() => taskStatusOf(page, headers, requisitionNo)).toBe(3);

  // 5) 扫码：数量默认填入剩余待拣量，直接确定
  await row.getByRole('button', { name: '扫码' }).click();

  const scanDialog = page.locator('.el-dialog').filter({ hasText: '扫码拣货' });
  await expect(scanDialog).toBeVisible();
  await scanDialog.getByRole('button', { name: '确定' }).click();
  await expect(scanDialog).toBeHidden();

  // 已拣数量应等于需求数量（读表格里的数字列）。
  // 数量列现在按「最多 4 位、去掉尾随 0」展示，5.0000 会渲染成 5；
  // 断言数字本身而不是补零格式，否则等于把展示格式写进用例。
  await expect(row.locator('td').nth(5)).toHaveText('5');

  // 6) 提交：二次确认后扣减库存 → 待发货(4)
  await row.getByRole('button', { name: '提交' }).click();
  await page.getByRole('button', { name: '确认提交' }).click();
  await expect.poll(() => taskStatusOf(page, headers, requisitionNo)).toBe(4);

  // 7) 关键断言：库存真的减少了 5，而不是只有界面变绿
  const after = await onHandOfMaterial1(page.request, headers);
  expect(after).toBeCloseTo(before - quantity, 4);

  // 8) 要料单状态必须跟着拣货推进到「待发货」。
  // 之前这里是个真实缺口：任务已提交、库存已扣，单据却一直停在「已分配」，
  // 计划员看不到货已拣出，也就不会安排发货。
  const requisition = await page.request.get(`/api/outbound/requisitions/${requisitionId}`, { headers });
  expect(requisition.status()).toBe(200);
  expect(((await requisition.json()) as { status: number }).status).toBe(4);
});
