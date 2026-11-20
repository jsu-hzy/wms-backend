/** 与后端 Contracts 一一对应的类型。字段名必须与 JSON 一致（camelCase）。 */

export interface LoginResponse {
  token: string;
  expiresAt: string;
  userName: string;
  displayName: string;
  permissions: string[];
}

export interface CurrentUserResponse {
  userName: string;
  displayName: string;
  permissions: string[];
}

export interface MaterialListItem {
  id: number;
  materialCode: string;
  materialName: string;
  baseUnitCode: string;
  isBatchManaged: boolean;
  isShelfLifeManaged: boolean;
  isInspectionExempt: boolean;
  isActive: boolean;
}

export interface WarehouseDto {
  id: number;
  warehouseCode: string;
  warehouseName: string;
  isVirtual: boolean;
  isActive: boolean;
}

/** 库区：1 收货 / 2 存储 / 3 拣货 / 4 发货 / 5 不良品 / 6 在途 */
export interface ZoneDto {
  id: number;
  zoneCode: string;
  zoneName: string;
  warehouseId: number;
  zoneType: number;
  isActive: boolean;
}

/** 货位。 */
export interface LocationDto {
  id: number;
  locationCode: string;
  zoneId: number;
  maxCapacity: number;
  isMixAllowed: boolean;
  pickSequence: number;
  isActive: boolean;
}

/** 员工。zoneIds 是可作业库区（PDA 数据权限的落点）。 */
export interface EmployeeDto {
  id: number;
  employeeNo: string;
  employeeName: string;
  isActive: boolean;
  zoneIds: number[];
}

export interface PartnerDto {
  id: number;
  partnerCode: string;
  partnerName: string;
  partnerType: number;
  contactPerson: string | null;
  contactPhone: string | null;
  isActive: boolean;
}

/** 伙伴类型：1 供应商 2 客户 3 两者 */
export const PARTNER_TYPE_LABEL: Record<number, string> = {
  1: '供应商',
  2: '客户',
  3: '供应商/客户'
};
