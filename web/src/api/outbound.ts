import http from './http';

/** 拣货任务状态：1 待领取 2 待拣货 3 拣货中 4 待发货 5 已取消 */
export const PICK_STATUS_LABEL: Record<number, string> = {
  1: '待领取',
  2: '待拣货',
  3: '拣货中',
  4: '待发货',
  5: '已取消'
};

export const PICK_STATUS_TAG: Record<number, 'success' | 'warning' | 'info' | 'danger'> = {
  1: 'info',
  2: 'warning',
  3: 'warning',
  4: 'success',
  5: 'info'
};

/** 要料单状态：1 新建 2 已分配 3 拣货中 4 待发货 5 待接收 6 部分接收 7 已完成 */
export const REQUISITION_STATUS_LABEL: Record<number, string> = {
  1: '新建',
  2: '已分配',
  3: '拣货中',
  4: '待发货',
  5: '待接收',
  6: '部分接收',
  7: '已完成'
};

export const REQUISITION_STATUS_TAG: Record<number, 'success' | 'warning' | 'info' | 'danger'> = {
  1: 'info',
  2: 'warning',
  3: 'warning',
  4: 'success',
  5: 'warning',
  6: 'warning',
  7: 'success'
};

export const PRIORITY_LABEL: Record<number, string> = {
  1: '紧急',
  2: '普通',
  3: '低'
};

export interface RequisitionLineDto {
  lineNumber: number;
  materialId: number;
  unitCode: string;
  requestedQuantity: number;
  allocatedQuantity: number;
  status: number;
}

export interface RequisitionDto {
  id: number;
  requisitionNo: string;
  warehouseId: number;
  status: number;
  priority: number;
  totalRequestedQuantity: number;
  lines: RequisitionLineDto[];
}

export interface RequisitionLinePayload {
  materialId: number;
  unitCode: string;
  requestedQuantity: number;
}

export interface CreateRequisitionPayload {
  requisitionNo: string;
  warehouseId: number;
  requesterDept?: string;
  requesterName?: string;
  priority?: number;
  lines: RequisitionLinePayload[];
}

export async function listRequisitions(status?: number): Promise<RequisitionDto[]> {
  const { data } = await http.get<RequisitionDto[]>('/outbound/requisitions', {
    params: { status, take: 200 }
  });
  return data;
}

export async function createRequisition(payload: CreateRequisitionPayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/outbound/requisitions', payload);
  return data.id;
}

export async function shipRequisition(id: number): Promise<void> {
  await http.post(`/outbound/requisitions/${id}/ship`);
}

export async function releaseRequisition(id: number): Promise<void> {
  await http.post(`/outbound/requisitions/${id}/release`);
}

export interface PickTaskDto {
  id: number;
  taskNo: string;
  requisitionNo: string;
  zoneId: number;
  materialId: number;
  unitCode: string;
  requiredQuantity: number;
  allocatedQuantity: number;
  pickedQuantity: number;
  status: number;
  operatorId: number | null;
}

export async function listPickTasks(status?: number, zoneId?: number): Promise<PickTaskDto[]> {
  const { data } = await http.get<PickTaskDto[]>('/outbound/pick-tasks', {
    params: { status, zoneId, take: 200 }
  });
  return data;
}

/**
 * 领取任务。操作人由服务端从令牌里取（employee_id），前端不再传 ——
 * 传了也能被冒用，这正是要堵的漏洞。
 */
export async function claimTask(id: number): Promise<void> {
  await http.post(`/outbound/pick-tasks/${id}/claim`);
}

export async function startPicking(id: number): Promise<void> {
  await http.post(`/outbound/pick-tasks/${id}/start`);
}

export async function scanTask(id: number, quantity: number): Promise<void> {
  await http.post(`/outbound/pick-tasks/${id}/scan`, null, { params: { quantity } });
}

export async function submitTask(id: number): Promise<void> {
  await http.post(`/outbound/pick-tasks/${id}/submit`);
}
