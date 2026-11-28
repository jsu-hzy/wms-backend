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

/**
 * 指定物料在仓库 1 的**可分配**库存：只算「可用(1)」状态的余额行。
 *
 * 必须按物料过滤：用例要的是某个具体物料（E2E 里是物料 1），
 * 把全库所有物料的可用量加在一起会得出"还有 509"这种误导结论，
 * 于是补货被跳过、建单一发就 422（本项反复踩过）。
 */
export async function availableQuantity(
  page: Page,
  headers: Record<string, string>,
  materialId = 1
): Promise<number> {
  const response = await page.request.get('/api/inventory/balances?warehouseId=1&take=1000', { headers });
  const rows = (await response.json()) as { materialId: number; status: number; available: number }[];

  // 状态同理：待检(2)、在途(4) 的行也有 available 值，但它们分配不到
  return rows
    .filter((row) => row.status === 1 && row.materialId === materialId)
    .reduce((sum, row) => sum + row.available, 0);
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
