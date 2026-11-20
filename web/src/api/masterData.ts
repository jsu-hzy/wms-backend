import http from './http';
import type {
  MaterialListItem,
  WarehouseDto,
  PartnerDto,
  ZoneDto,
  LocationDto,
  EmployeeDto
} from './types';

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

export interface CreateEmployeePayload {
  employeeNo: string;
  employeeName: string;
}

export interface UpdateEmployeePayload {
  employeeName: string;
}

export async function listEmployees(isActive?: boolean): Promise<EmployeeDto[]> {
  const { data } = await http.get<EmployeeDto[]>('/master-data/employees', {
    params: { isActive }
  });
  return data;
}

export async function createEmployee(payload: CreateEmployeePayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/master-data/employees', payload);
  return data.id;
}

export async function updateEmployee(id: number, payload: UpdateEmployeePayload): Promise<void> {
  await http.put(`/master-data/employees/${id}`, payload);
}

export async function setEmployeeActive(id: number, active: boolean): Promise<void> {
  await http.patch(`/master-data/employees/${id}/active`, null, { params: { active } });
}

/**
 * 设置可作业库区：**整体替换**，不是增量追加。
 * 传空数组表示收回全部库区权限（调岗、离职前收权都是合法场景）。
 */
export async function setEmployeeZones(id: number, zoneIds: number[]): Promise<void> {
  await http.put(`/master-data/employees/${id}/zones`, { zoneIds });
}

export interface CreateWarehousePayload {
  warehouseCode: string;
  warehouseName: string;
  /**
   * 是否在途虚拟仓。
   *
   * 前端不把它做成可勾选项，固定传 false（见 createWarehouse 调用方注释）：
   * 在途仓不是真仓库 —— 它不参与货位管理，报表统计必须排除，
   * 否则「在途」与「在库」会被算两遍，总库存凭空翻倍。
   */
  isVirtual: boolean;
}

export interface UpdateWarehousePayload {
  warehouseName: string;
}

export async function createWarehouse(payload: CreateWarehousePayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/master-data/warehouses', payload);
  return data.id;
}

export async function updateWarehouse(id: number, payload: UpdateWarehousePayload): Promise<void> {
  await http.put(`/master-data/warehouses/${id}`, payload);
}

/** 启用/停用仓库。主数据一律停用代替删除（唯一允许物理删除的是 UnitConversion）。 */
export async function setWarehouseActive(id: number, active: boolean): Promise<void> {
  await http.patch(`/master-data/warehouses/${id}/active`, null, { params: { active } });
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

export async function listZones(warehouseId?: number): Promise<ZoneDto[]> {
  const { data } = await http.get<ZoneDto[]>('/master-data/zones', {
    params: { warehouseId }
  });
  return data;
}

export interface CreateZonePayload {
  zoneCode: string;
  zoneName: string;
  warehouseId: number;
  zoneType: number;
}

export interface UpdateZonePayload {
  zoneName: string;
  zoneType: number;
}

export async function createZone(payload: CreateZonePayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/master-data/zones', payload);
  return data.id;
}

export async function updateZone(id: number, payload: UpdateZonePayload): Promise<void> {
  await http.put(`/master-data/zones/${id}`, payload);
}

export async function setZoneActive(id: number, active: boolean): Promise<void> {
  await http.patch(`/master-data/zones/${id}/active`, null, { params: { active } });
}

export async function listLocations(zoneId?: number): Promise<LocationDto[]> {
  const { data } = await http.get<LocationDto[]>('/master-data/locations', {
    params: { zoneId }
  });
  return data;
}

export interface CreateLocationPayload {
  locationCode: string;
  zoneId: number;
  maxCapacity: number;
  isMixAllowed: boolean;
  pickSequence: number;
  aisleCode?: string | null;
  rackNo?: string | null;
  levelNo?: number | null;
  positionNo?: string | null;
}

export interface UpdateLocationPayload {
  maxCapacity: number;
  isMixAllowed: boolean;
  pickSequence: number;
}

export async function createLocation(payload: CreateLocationPayload): Promise<number> {
  const { data } = await http.post<{ id: number }>('/master-data/locations', payload);
  return data.id;
}

export async function updateLocation(id: number, payload: UpdateLocationPayload): Promise<void> {
  await http.put(`/master-data/locations/${id}`, payload);
}

export async function setLocationActive(id: number, active: boolean): Promise<void> {
  await http.patch(`/master-data/locations/${id}/active`, null, { params: { active } });
}
