import http from './http';

/** 库存状态：1 可用 2 待检 3 冻结 4 在途 */
export const STOCK_STATUS_LABEL: Record<number, string> = {
  1: '可用',
  2: '待检',
  3: '冻结',
  4: '在途'
};

export const STOCK_STATUS_TAG: Record<number, 'success' | 'warning' | 'info' | 'danger'> = {
  1: 'success',
  2: 'warning',
  3: 'info',
  4: 'warning'
};

/** 流水类型，与后端 StockMoveType 对齐 */
export const MOVE_TYPE_LABEL: Record<number, string> = {
  1: '收货入库',
  2: '上架',
  3: '质检放行',
  4: '拣货出库',
  5: '发货转在途',
  6: '接收确认',
  7: '拒收退回',
  8: '盘点调整',
  9: '库内移库',
  10: '冻结',
  11: '解冻'
};

export interface OnHandRow {
  materialId: number;
  warehouseId: number;
  status: number;
  onHand: number;
  allocated: number;
  frozen: number;
  available: number;
  locationCount: number;
  labelCount: number;
}

export interface DailyRow {
  occurDate: string;
  materialId: number;
  warehouseId: number;
  moveType: number;
  quantityDelta: number;
  transactionCount: number;
}

export interface PickProgressRow {
  zoneId: number;
  status: number;
  taskCount: number;
  requiredQuantity: number;
  pickedQuantity: number;
  completionRate: number;
}

export interface ReconciliationMismatch {
  labelId: number;
  locationId: number;
  onHand: number;
  transactionDelta: number;
  difference: number;
}

export interface ReconciliationReport {
  checkedAt: string;
  comparedGroups: number;
  mismatchCount: number;
  totalOnHand: number;
  totalTransactionDelta: number;
  mismatches: ReconciliationMismatch[];
}

export async function fetchOnHand(): Promise<OnHandRow[]> {
  const { data } = await http.get<OnHandRow[]>('/reports/inventory-onhand');
  return data;
}

export async function fetchDaily(days = 7): Promise<DailyRow[]> {
  const { data } = await http.get<DailyRow[]>('/reports/transaction-daily', { params: { days } });
  return data;
}

export async function fetchPickProgress(): Promise<PickProgressRow[]> {
  const { data } = await http.get<PickProgressRow[]>('/reports/pick-progress');
  return data;
}

export async function runReconcile(): Promise<ReconciliationReport> {
  const { data } = await http.get<ReconciliationReport>('/inventory/reconcile');
  return data;
}
