import { defineStore } from 'pinia';
import { computed, ref } from 'vue';
import { listMaterials, listWarehouses, listZones, listLocations } from '@/api/masterData';
import type { MaterialListItem, LocationOption, WarehouseDto, ZoneOption } from '@/api/types';

/**
 * 主数据字典（物料 / 仓库 / 库区 / 货位）。
 *
 * 为什么放在前端缓存，而不是让每个后端 DTO 都带名称？
 * 1. 主数据量很小，一次拉全量即可；
 * 2. 出库/库存域不该为了显示名称去 join 主数据表 —— 那会让"每域一个 DbContext"的边界松掉；
 * 3. 一个字典覆盖所有页面，比在 10 个 DTO 里各加字段更省事，也不会字段名不一致。
 *
 * 取不到时显示 #Id 而不是空白：让人一眼看出"是字典没加载"，而不是数据丢了。
 */
export const useCatalogStore = defineStore('catalog', () => {
  const materials = ref<MaterialListItem[]>([]);
  const warehouses = ref<WarehouseDto[]>([]);
  const zones = ref<ZoneOption[]>([]);
  const locations = ref<LocationOption[]>([]);
  const loading = ref(false);
  const loaded = ref(false);

  const materialById = computed(() => new Map(materials.value.map((item) => [item.id, item])));
  const warehouseById = computed(() => new Map(warehouses.value.map((item) => [item.id, item])));
  const zoneById = computed(() => new Map(zones.value.map((item) => [item.id, item])));
  const locationById = computed(() => new Map(locations.value.map((item) => [item.id, item])));

  async function ensureLoaded(): Promise<void> {
    if (loaded.value || loading.value) {
      return;
    }

    loading.value = true;
    try {
      const [materialList, warehouseList, zoneList, locationList] = await Promise.all([
        listMaterials(),
        listWarehouses(),
        listZones(),
        listLocations()
      ]);
      materials.value = materialList;
      warehouses.value = warehouseList;
      zones.value = zoneList;
      locations.value = locationList;
      loaded.value = true;
    } catch {
      // 字典加载失败不该让页面白屏：调用方会退回显示 #Id
    } finally {
      loading.value = false;
    }
  }

  /** 物料：编码 + 名称 */
  function materialLabel(id: number | null | undefined): string {
    if (id === null || id === undefined) return '—';
    const material = materialById.value.get(id);
    return material ? `${material.materialCode} ${material.materialName}` : `#${id}`;
  }

  /** 仓库：编码 */
  function warehouseLabel(id: number | null | undefined): string {
    if (id === null || id === undefined) return '—';
    return warehouseById.value.get(id)?.warehouseCode ?? `#${id}`;
  }

  /** 库区：编码 */
  function zoneLabel(id: number | null | undefined): string {
    if (id === null || id === undefined) return '—';
    return zoneById.value.get(id)?.zoneCode ?? `#${id}`;
  }

  /** 货位：编码 */
  function locationLabel(id: number | null | undefined): string {
    if (id === null || id === undefined) return '—';
    return locationById.value.get(id)?.locationCode ?? `#${id}`;
  }

  return {
    materials,
    warehouses,
    zones,
    locations,
    loaded,
    loading,
    ensureLoaded,
    materialLabel,
    warehouseLabel,
    zoneLabel,
    locationLabel
  };
});
