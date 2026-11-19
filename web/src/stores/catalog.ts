import { defineStore } from 'pinia';
import { computed, ref } from 'vue';
import { listMaterials } from '@/api/masterData';
import type { MaterialListItem } from '@/api/types';

/**
 * 主数据字典（目前只有物料）。
 *
 * 为什么放在前端缓存，而不是让每个后端 DTO 都带 materialName？
 * 1. 主数据量很小（几十到几百条），一次拉全量即可；
 * 2. 出库/库存域不该为了显示名称去 join 主数据表 —— 那会让"每域一个 DbContext"的边界松掉；
 * 3. 一个字典覆盖所有页面，比在 6 个 DTO 里各加两个字段更省事，也不会有字段名不一致。
 *
 * 取不到时显示 #Id 而不是空白：让人一眼看出"是字典没加载"，而不是数据丢了。
 */
export const useCatalogStore = defineStore('catalog', () => {
  const materials = ref<MaterialListItem[]>([]);
  const loading = ref(false);
  const loaded = ref(false);

  const byId = computed(() => new Map(materials.value.map((item) => [item.id, item])));

  async function ensureLoaded(): Promise<void> {
    if (loaded.value || loading.value) {
      return;
    }

    loading.value = true;
    try {
      materials.value = await listMaterials();
      loaded.value = true;
    } catch {
      // 字典加载失败不该让页面白屏：调用方会退回显示 #Id
    } finally {
      loading.value = false;
    }
  }

  /** 物料显示名：编码 + 名称，例如 "MAT-001 冷轧钢板" */
  function materialLabel(id: number | null | undefined): string {
    if (id === null || id === undefined) {
      return '—';
    }

    const material = byId.value.get(id);
    return material ? `${material.materialCode} ${material.materialName}` : `#${id}`;
  }

  return { materials, loaded, loading, ensureLoaded, materialLabel };
});
