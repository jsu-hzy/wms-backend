import { test, expect, type APIRequestContext, type Page } from '@playwright/test';
import { authHeaders, ensureStock } from './helpers';

/**
 * 发货：要料单从「待发货」把货转入在途虚仓。
 *
 * 为什么补这一条？
 * 出库链路的 E2E 之前全部停在「待发货」——`POST /requisitions/{id}/ship`
 * 有实现、有按钮，但没有任何自动化验证。而它是"货离开实体仓"的唯一一步，
 * 出错的表现很隐蔽：账面看起来都对，只是货从此"在路上"没人管。
 *
 * 断言设计（三层）：
 * 1. 在途仓余额 +N  → 货确实进了在途仓，不是凭空消失；
 * 2. 全库合计 +N    → 拣货已扣过 N，发货是把这 N 补到在途仓，所以相对"拣货后"应回升 N；
 * 3. 重复发货被拒   → 幂等保护生效（同一单不能发两次，否则在途会翻倍）。
 */

async function login(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill('admin');
  await page.getByPlaceholder('请输入密码').fill('Admin@12345');
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);
}

interface OnHandRow {
  materialId: number;
  warehouseId: number;
  onHand: number;
}

async function onHandRows(request: APIRequestContext, headers: Record<string, string>): Promise<OnHandRow[]> {
  const response = await request.get('/api/reports/inventory-onhand', { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as OnHandRow[];
}

/** 在途虚仓的 Id 集合（按 IsVirtual 判定，不写死 Id=2）。 */
async function transitWarehouseIds(
  request: APIRequestContext,
  headers: Record<string, string>
): Promise<Set<number>> {
  const response = await request.get('/api/master-data/warehouses', { headers });
  const rows = (await response.json()) as { id: number; isVirtual: boolean }[];
  return new Set(rows.filter((row) => row.isVirtual).map((row) => row.id));
}

async function pickTaskOf(
  request: APIRequestContext,
  headers: Record<string, string>,
  requisitionNo: string
): Promise<number> {
  const response = await request.get('/api/outbound/pick-tasks', { headers });
  const tasks = (await response.json()) as { id: number; requisitionNo: string }[];
  const task = tasks.find((item) => item.requisitionNo === requisitionNo);
  expect(task, `未找到要料单 ${requisitionNo} 对应的拣货任务`).toBeTruthy();
  return task!.id;
}

test('发货：货转入在途仓，全库合计回升，重复发货被拒', async ({ page }) => {
  await login(page);

  const headers = await authHeaders(page);
  await ensureStock(page, headers, 10);

  const requisitionNo = `ZZ-SHIP-${Date.now()}`;
  const quantity = 3;

  // 1) 建要料单（自动分配 + 生成拣货任务）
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

  // 2) 拣货走接口（界面动线已由 u3 覆盖），目的是把单据推到「待发货」
  const taskId = await pickTaskOf(page.request, headers, requisitionNo);

  for (const step of [
    `/api/outbound/pick-tasks/${taskId}/claim?operatorId=1`,
    `/api/outbound/pick-tasks/${taskId}/start`,
    `/api/outbound/pick-tasks/${taskId}/scan?quantity=${quantity}`,
    `/api/outbound/pick-tasks/${taskId}/submit`
  ]) {
    const response = await page.request.post(step, { headers });
    expect(response.status(), `${step} -> ${await response.text()}`).toBe(204);
  }

  const beforeShip = await page.request.get(`/api/outbound/requisitions/${requisitionId}`, { headers });
  expect(((await beforeShip.json()) as { status: number }).status).toBe(4); // 4 = 待发货

  // 3) 记录发货前的两个基数
  const transitIds = await transitWarehouseIds(page.request, headers);
  const rowsBefore = await onHandRows(page.request, headers);
  const totalBefore = rowsBefore.reduce((sum, row) => sum + row.onHand, 0);
  const transitBefore = rowsBefore
    .filter((row) => transitIds.has(row.warehouseId))
    .reduce((sum, row) => sum + row.onHand, 0);

  // 4) 界面发货
  await page.getByRole('menuitem', { name: '要料单' }).click();
  await expect(page).toHaveURL(/\/outbound\/requisitions/);

  const row = page.locator('tbody tr', { hasText: requisitionNo }).first();
  await expect(row).toBeVisible();
  await row.getByRole('button', { name: '发货' }).click();
  await page.getByRole('button', { name: '确认发货' }).click();

  await expect(page.getByText('已发货，货在在途仓')).toBeVisible();

  // 5) 在途仓 +N，全库合计回升 N（拣货时已经扣过 N）
  const rowsAfter = await onHandRows(page.request, headers);
  const totalAfter = rowsAfter.reduce((sum, row) => sum + row.onHand, 0);
  const transitAfter = rowsAfter
    .filter((row) => transitIds.has(row.warehouseId))
    .reduce((sum, row) => sum + row.onHand, 0);

  expect(transitAfter).toBeCloseTo(transitBefore + quantity, 4);
  expect(totalAfter).toBeCloseTo(totalBefore + quantity, 4);

  // 6) 单据状态必须跟着推进到「待接收(5)」：
  //    停在「待发货」的话，看板上"还等着发"的单里会混进已经在途的
  const afterShip = await page.request.get(`/api/outbound/requisitions/${requisitionId}`, { headers });
  expect(((await afterShip.json()) as { status: number }).status).toBe(5);

  // 7) 重复发货必须被拦：界面不再提供该动作，接口层也必须拒绝
  //    （否则在途仓会被记两次，货凭空多出一份）
  await page.reload();
  await page.getByRole('menuitem', { name: '要料单' }).click();

  const sameRow = page.locator('tbody tr', { hasText: requisitionNo }).first();
  await expect(sameRow).toBeVisible();
  await expect(sameRow).toContainText('待接收');
  await expect(sameRow.getByRole('button', { name: '发货' })).toHaveCount(0);

  const reship = await page.request.post(`/api/outbound/requisitions/${requisitionId}/ship`, { headers });
  expect(reship.status()).toBe(422);

  // 失败后数据不能被改动
  const rowsFinal = await onHandRows(page.request, headers);
  const transitFinal = rowsFinal
    .filter((row) => transitIds.has(row.warehouseId))
    .reduce((sum, row) => sum + row.onHand, 0);

  expect(transitFinal).toBeCloseTo(transitAfter, 4);
});
