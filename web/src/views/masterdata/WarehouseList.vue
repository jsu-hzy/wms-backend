<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { listWarehouses } from '@/api/masterData';
import { extractMessage } from '@/api/http';
import type { WarehouseDto } from '@/api/types';

const rows = ref<WarehouseDto[]>([]);
const loading = ref(false);

async function load(): Promise<void> {
  loading.value = true;
  try {
    rows.value = await listWarehouses();
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载仓库失败'));
  } finally {
    loading.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">仓库与库区</h2>
      <span class="wms-page__meta">共 {{ rows.length }} 个仓库</span>
    </div>

    <div class="wms-panel">
      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="warehouseCode" label="编码" width="160" />
        <el-table-column prop="warehouseName" label="名称" min-width="220" />
        <el-table-column label="类型" width="160" align="center">
          <template #default="{ row }">
            <!-- 在途虚拟仓必须显式标出来：报表统计要排除它，否则会虚增在库量 -->
            <el-tag :type="row.isVirtual ? 'warning' : 'info'" size="small" effect="plain">
              {{ row.isVirtual ? '在途虚拟仓' : '实体仓' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
              {{ row.isActive ? '启用' : '停用' }}
            </el-tag>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有维护仓库</div>
        </template>
      </el-table>
    </div>
  </div>
</template>

<style scoped>
.wms-page__meta {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
