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

export interface CreatePartnerPayload {
  partnerCode: string;
  partnerName: string;
  partnerType: number;
  contactPerson?: string | null;
  contactPhone?: string | null;
  address?: string | null;
}

export interface UpdatePartnerPayload {
  partnerName: string;
  partnerType: number;
  contactPerson?: string | null;
  contactPhone?: string | null;
  address?: string | null;
}

export async function createPartner(payload: CreatePartnerPayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/master-data/partners', payload);
  return data.id;
}

export async function updatePartner(id: number, payload: UpdatePartnerPayload): Promise<void> {
  await http.put(`/master-data/partners/${id}`, payload);
}

export interface CreateMaterialPayload {
  materialCode: string;
  materialName: string;
  baseUnitCode: string;
  isBatchManaged: boolean;
  isShelfLifeManaged: boolean;
  isInspectionExempt: boolean;
  safetyStock: number;
  specification?: string | null;
  categoryCode?: string | null;
  remark?: string | null;
}

export interface UpdateMaterialPayload {
  materialName: string;
  isInspectionExempt: boolean;
  safetyStock: number;
  specification?: string | null;
  categoryCode?: string | null;
  remark?: string | null;
}

export async function createMaterial(payload: CreateMaterialPayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/master-data/materials', payload);
  return data.id;
}

export async function updateMaterial(id: number, payload: UpdateMaterialPayload): Promise<void> {
  await http.put(`/master-data/materials/${id}`, payload);
}

export interface ZoneOption {
  id: number;
  zoneCode: string;
  zoneName: string;
  warehouseId: number;
  zoneType: number;
}

export async function listZones(warehouseId?: number): Promise<ZoneOption[]> {
  const { data } = await http.get<ZoneOption[]>('/master-data/zones', {
    params: { warehouseId }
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
