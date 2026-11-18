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

export async function claimTask(id: number, operatorId: number): Promise<void> {
  await http.post(`/outbound/pick-tasks/${id}/claim`, null, { params: { operatorId } });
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
