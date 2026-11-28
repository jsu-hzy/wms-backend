import type { Page } from '@playwright/test';

/**
 * E2E 共用工具。
 *
 * 为什么需要 ensureStock？
 * 出库类用例（拣货、建要料单）会**真的扣库存**，跑几轮之后可用量就归零，
 * 于是断言在"库存不足"上失败 —— 看起来像功能坏了，其实是测试自己把数据吃光了。
 * 这里在用例开始前检查可用量，不足就自动补一批货，让测试可以反复运行。
 */

export async function authHeaders(page: Page): Promise<Record<string, string>> {
  return page.evaluate(() => ({ Authorization: `Bearer ${localStorage.getItem('wms.token') ?? ''}` }));
}

/** 仓库 1 的**可分配**库存：只算「可用(1)」状态的余额行 */
export async function availableQuantity(page: Page, headers: Record<string, string>): Promise<number> {
  const response = await page.request.get('/api/inventory/balances?warehouseId=1&take=1000', { headers });
  const rows = (await response.json()) as { status: number; available: number }[];

  // 必须过滤状态：balances 接口会返回待检(2)、在途(4) 等行，
  // 它们的 available 同样按「现存 − 分配 − 冻结」算出来，看着有货却分配不到 ——
  // 不过滤就会一直以为"还够"，实际一建单就 422（本项实测踩到）。
  return rows.filter((row) => row.status === 1).reduce((sum, row) => sum + row.available, 0);
}

/**
 * 保证仓库 1 至少有 need 的可用量；不足时通过"建收货单 + 点收"补货。
 * 用业务接口补货而不是直接改库，避免测试绕过真实路径。
 */
export async function ensureStock(
  page: Page,
  headers: Record<string, string>,
  need = 10
): Promise<void> {
  const available = await availableQuantity(page, headers);

  if (available >= need) {
    return;
  }

  const receiptNo = `ZZ-E2E-RC-FILL-${Date.now()}`;
  const quantity = Math.max(need * 5, 50);

  const created = await page.request.post('/api/inbound/receipts', {
    headers,
    data: {
      receiptNo,
      warehouseId: 1,
      sourceType: 1,
      supplierId: 1,
      lines: [{ materialId: 1, unitCode: 'KG', expectedQuantity: quantity }]
    }
  });

  if (created.status() !== 201) {
    throw new Error(`补货建单失败：${created.status()} ${await created.text()}`);
  }

  const id = ((await created.json()) as { id: number }).id;

  const received = await page.request.post(`/api/inbound/receipts/${id}/lines/receive`, {
    headers,
    data: { lineNumber: 1, receivedQuantity: quantity, rejectedQuantity: 0, batchNo: 'ZZ-FILL' }
  });

  if (received.status() !== 204) {
    throw new Error(`补货点收失败：${received.status()} ${await received.text()}`);
  }
}
