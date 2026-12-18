import { CrudApi } from '@/core/crudApi';
import http from './http';
import type { EmployeeDto, MaterialListItem, PartnerDto, WarehouseDto, ZoneDto, LocationDto } from './types';

/**
 * 主数据接口。
 *
 * 六个资源的 CRUD 形状完全一致，差异只有路径和字段类型，
 * 所以统一继承 CrudApi，只声明 resource；不再一个函数一个函数地抄。
 * 主数据量小，列表一次拉完，前端做客户端分页（将来接服务端分页只改基类）。
 */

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

class MaterialApi extends CrudApi<MaterialListItem, CreateMaterialPayload, UpdateMaterialPayload> {
  protected readonly resource = '/master-data/materials';
}

export interface CreateWarehousePayload {
  warehouseCode: string;
  warehouseName: string;
  /**
   * 是否在途虚拟仓。
   *
   * 前端不把它做成可勾选项，固定传 false：在途仓不是真仓库 —— 它不参与货位管理，
   * 报表统计必须排除，否则「在途」与「在库」会被算两遍，总库存凭空翻倍。
   */
  isVirtual: boolean;
}

export interface UpdateWarehousePayload {
  warehouseName: string;
}

class WarehouseApi extends CrudApi<WarehouseDto, CreateWarehousePayload, UpdateWarehousePayload> {
  protected readonly resource = '/master-data/warehouses';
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

class PartnerApi extends CrudApi<PartnerDto, CreatePartnerPayload, UpdatePartnerPayload> {
  protected readonly resource = '/master-data/partners';
}

export interface CreateEmployeePayload {
  employeeNo: string;
  employeeName: string;
}

export interface UpdateEmployeePayload {
  employeeName: string;
}

class EmployeeApi extends CrudApi<EmployeeDto, CreateEmployeePayload, UpdateEmployeePayload> {
  protected readonly resource = '/master-data/employees';

  /**
   * 设置可作业库区：**整体替换**，不是增量追加。
   * 传空数组表示收回全部库区权限（调岗、离职前收权都是合法场景）。
   */
  async setZones(id: number, zoneIds: number[]): Promise<void> {
    await http.put(`${this.resource}/${id}/zones`, { zoneIds });
  }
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

class ZoneApi extends CrudApi<ZoneDto, CreateZonePayload, UpdateZonePayload> {
  protected readonly resource = '/master-data/zones';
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

class LocationApi extends CrudApi<LocationDto, CreateLocationPayload, UpdateLocationPayload> {
  protected readonly resource = '/master-data/locations';
}

export const materialApi = new MaterialApi();
export const warehouseApi = new WarehouseApi();
export const partnerApi = new PartnerApi();
export const employeeApi = new EmployeeApi();
export const zoneApi = new ZoneApi();
export const locationApi = new LocationApi();
