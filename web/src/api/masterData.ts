import http from './http';
import type { MaterialListItem, WarehouseDto, PartnerDto } from './types';

/**
 * 主数据只读接口。
 *
 * 注意后端列表接口返回的是数组而不是分页对象（主数据量小，一把拉完）。
 * 前端在这里做客户端分页，是为了让表格组件的行为与将来真正的服务端分页一致，
 * 避免以后接分页时页面要重写。
 */

export async function listMaterials(keyword?: string, isActive?: boolean): Promise<MaterialListItem[]> {
  const { data } = await http.get<MaterialListItem[]>('/master-data/materials', {
    params: { keyword, isActive, take: 500 }
  });
  return data;
}

export async function listWarehouses(isActive?: boolean): Promise<WarehouseDto[]> {
  const { data } = await http.get<WarehouseDto[]>('/master-data/warehouses', {
    params: { isActive }
  });
  return data;
}

export async function listPartners(partnerType?: number, isActive?: boolean): Promise<PartnerDto[]> {
  const { data } = await http.get<PartnerDto[]>('/master-data/partners', {
    params: { partnerType, isActive }
  });
  return data;
}

export interface LocationOption {
  id: number;
  locationCode: string;
  zoneId: number;
}

export async function listLocations(zoneId?: number): Promise<LocationOption[]> {
  const { data } = await http.get<LocationOption[]>('/master-data/locations', {
    params: { zoneId }
  });
  return data;
}
