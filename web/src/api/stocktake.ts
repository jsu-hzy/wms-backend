import http from './http';

/** 计划状态：1 新建 2 进行中 3 已完成 4 已取消 */
export const PLAN_STATUS_LABEL: Record<number, string> = {
  1: '新建',
  2: '进行中',
  3: '已完成',
  4: '已取消'
};

export const PLAN_STATUS_TAG: Record<number, 'success' | 'warning' | 'info' | 'danger'> = {
  1: 'info',
  2: 'warning',
  3: 'success',
  4: 'info'
};

/** 行状态：1 待盘 2 已盘 3 待复盘 4 已确认 5 已过账 */
export const LINE_STATUS_LABEL: Record<number, string> = {
  1: '待盘',
  2: '已盘',
  3: '待复盘',
  4: '已确认',
  5: '已过账'
};

export interface StocktakeLineDto {
  id: number;
  balanceId: number | null;
  materialId: number;
  locationId: number;
  batchNo: string | null;
  unitCode: string;
  /** 盲盘未完成时服务端不返回，值为 null。 */
  bookQuantity: number | null;
  countedQuantity: number | null;
  varianceQuantity: number | null;
  status: number;
}

export interface StocktakeTaskDto {
  id: number;
  taskNo: string;
  zoneId: number;
  status: number;
  lines: StocktakeLineDto[];
}

export interface StocktakePlanDto {
  id: number;
  planNo: string;
  planName: string | null;
  warehouseId: number;
  zoneId: number | null;
  status: number;
  stocktakeMode: number;
  blindCount: boolean;
  plannedDate: string;
  totalLines: number;
  countedLines: number;
  varianceLines: number;
  tasks: StocktakeTaskDto[];
}

export interface CreatePlanPayload {
  planNo: string;
  warehouseId: number;
  plannedDate: string;
  zoneId?: number | null;
  stocktakeMode?: number;
  blindCount?: boolean;
  planName?: string | null;
  remark?: string | null;
}

export interface PostResultDto {
  planNo: string;
  adjustedLines: number;
  gainQuantity: number;
  lossQuantity: number;
}

export async function listPlans(status?: number): Promise<StocktakePlanDto[]> {
  const { data } = await http.get<StocktakePlanDto[]>('/inventory/stocktake/plans', {
    params: { status, take: 100 }
  });
  return data;
}

export async function getPlan(id: number): Promise<StocktakePlanDto> {
  const { data } = await http.get<StocktakePlanDto>(`/inventory/stocktake/plans/${id}`);
  return data;
}

export async function createPlan(payload: CreatePlanPayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/inventory/stocktake/plans', payload);
  return data.id;
}

export async function startPlan(id: number): Promise<void> {
  await http.post(`/inventory/stocktake/plans/${id}/start`);
}

export async function recordCount(id: number, lineId: number, countedQuantity: number): Promise<void> {
  await http.post(`/inventory/stocktake/plans/${id}/count`, { lineId, countedQuantity });
}

export async function postPlan(id: number): Promise<PostResultDto> {
  const { data } = await http.post<PostResultDto>(`/inventory/stocktake/plans/${id}/post`);
  return data;
}
