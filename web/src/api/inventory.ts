import http from './http';

export interface BalanceDto {
  id: number;
  labelId: number;
  materialId: number;
  warehouseId: number;
  zoneId: number;
  locationId: number;
  batchNo: string | null;
  status: number;
  onHand: number;
  allocated: number;
  frozen: number;
  available: number;
  expiryDate: string | null;
  inboundAt: string;
}

export async function listBalances(warehouseId?: number, materialId?: number): Promise<BalanceDto[]> {
  const { data } = await http.get<BalanceDto[]>('/inventory/balances', {
    params: { warehouseId, materialId, take: 500 }
  });
  return data;
}

export interface StocktakePostLinePayload {
  balanceId: number;
  countedQuantity: number;
  remark?: string | null;
}

export interface StocktakePostResult {
  sourceNo: string;
  adjustedLines: number;
  gainQuantity: number;
  lossQuantity: number;
}

export async function postStocktake(
  sourceNo: string,
  lines: StocktakePostLinePayload[]
): Promise<StocktakePostResult> {
  const { data } = await http.post<StocktakePostResult>('/inventory/stocktake/post', { sourceNo, lines });
  return data;
}
