import http from './http';

/** 收货单状态：1 待收 2 已收 3 质检中 4 已完成 5 已取消 */
export const RECEIPT_STATUS_LABEL: Record<number, string> = {
  1: '待收货',
  2: '已收货',
  3: '质检中',
  4: '已完成',
  5: '已取消'
};

export const RECEIPT_STATUS_TAG: Record<number, 'success' | 'warning' | 'info' | 'danger'> = {
  1: 'info',
  2: 'warning',
  3: 'warning',
  4: 'success',
  5: 'info'
};

/** 收货行状态：1 待收 2 已收 3 质检中 4 合格 5 不合格 6 已上架 */
export const LINE_STATUS_LABEL: Record<number, string> = {
  1: '待收',
  2: '已收',
  3: '质检中',
  4: '合格',
  5: '不合格',
  6: '已上架'
};

export const LINE_STATUS_TAG: Record<number, 'success' | 'warning' | 'info' | 'danger'> = {
  1: 'info',
  2: 'warning',
  3: 'warning',
  4: 'success',
  5: 'danger',
  6: 'success'
};

export interface ReceiptOrderLineDto {
  lineNumber: number;
  materialId: number;
  unitCode: string;
  expectedQuantity: number;
  receivedQuantity: number;
  rejectedQuantity: number;
  batchNo: string | null;
  expiryDate: string | null;
  status: number;
}

export interface ReceiptOrderDto {
  id: number;
  receiptNo: string;
  warehouseId: number;
  supplierId: number | null;
  sourceType: number;
  status: number;
  totalExpectedQty: number;
  actualArrivalAt: string | null;
  lines: ReceiptOrderLineDto[];
}

export interface ReceiptLinePayload {
  materialId: number;
  unitCode: string;
  expectedQuantity: number;
}

export interface CreateReceiptPayload {
  receiptNo: string;
  warehouseId: number;
  sourceType: number;
  supplierId?: number | null;
  sourceNo?: string | null;
  expectedArrivalDate?: string | null;
  remark?: string | null;
  lines: ReceiptLinePayload[];
}

export async function createReceipt(payload: CreateReceiptPayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/inbound/receipts', payload);
  return data.id;
}

export async function listReceipts(status?: number): Promise<ReceiptOrderDto[]> {
  const { data } = await http.get<ReceiptOrderDto[]>('/inbound/receipts', {
    params: { status, take: 100 }
  });
  return data;
}

export async function getReceipt(id: number): Promise<ReceiptOrderDto> {
  const { data } = await http.get<ReceiptOrderDto>(`/inbound/receipts/${id}`);
  return data;
}

export interface ReceiveLinePayload {
  lineNumber: number;
  receivedQuantity: number;
  rejectedQuantity: number;
  batchNo?: string | null;
  productionDate?: string | null;
  expiryDate?: string | null;
}

export async function receiveLine(receiptId: number, payload: ReceiveLinePayload): Promise<void> {
  await http.post(`/inbound/receipts/${receiptId}/lines/receive`, payload);
}

export async function startInspection(receiptId: number, lineNumber: number): Promise<void> {
  await http.post(`/inbound/receipts/${receiptId}/lines/${lineNumber}/inspect-start`);
}

export async function submitInspection(
  receiptId: number,
  lineNumber: number,
  qualifiedQuantity: number,
  unqualifiedQuantity: number
): Promise<void> {
  await http.post(`/inbound/receipts/${receiptId}/lines/inspect`, {
    lineNumber,
    qualifiedQuantity,
    unqualifiedQuantity
  });
}

/** 上架结果：任务号 + 实际移出/移入货位 + 数量。 */
export interface PutawayResult {
  taskNo: string;
  fromLocationId: number;
  toLocationId: number;
  quantity: number;
}

export async function putawayLine(
  receiptId: number,
  lineNumber: number,
  targetLocationId: number
): Promise<PutawayResult> {
  const { data } = await http.post<PutawayResult>(
    `/inbound/receipts/${receiptId}/lines/${lineNumber}/putaway`,
    null,
    { params: { targetLocationId } }
  );
  return data;
}
