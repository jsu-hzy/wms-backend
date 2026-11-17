<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { listMaterials } from '@/api/masterData';
import { extractMessage } from '@/api/http';
import type { MaterialListItem } from '@/api/types';

const rows = ref<MaterialListItem[]>([]);
const loading = ref(false);
const keyword = ref('');
const activeFilter = ref<'' | 'true' | 'false'>('');

// 后端一次返回全量（主数据量小），分页在前端做：
// 表格行为与将来的服务端分页保持一致，以后换接口页面不用重写
const page = ref(1);
const pageSize = ref(20);
const total = computed(() => rows.value.length);
const pagedRows = computed(() => {
  const start = (page.value - 1) * pageSize.value;
  return rows.value.slice(start, start + pageSize.value);
});

async function load(): Promise<void> {
  loading.value = true;
  try {
    const isActive = activeFilter.value === '' ? undefined : activeFilter.value === 'true';
    rows.value = await listMaterials(keyword.value || undefined, isActive);
    page.value = 1;
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载物料失败'));
  } finally {
    loading.value = false;
  }
}

function reset(): void {
  keyword.value = '';
  activeFilter.value = '';
  void load();
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">物料主数据</h2>
      <span class="wms-page__meta">共 {{ total }} 条</span>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-input v-model="keyword" placeholder="物料编码或名称" clearable style="width: 240px" @keyup.enter="load" />
        <el-select v-model="activeFilter" placeholder="启用状态" clearable style="width: 140px">
          <el-option label="启用" value="true" />
          <el-option label="停用" value="false" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
        <el-button @click="reset">重置</el-button>
      </div>

      <el-table v-loading="loading" :data="pagedRows" class="wms-table" border stripe>
        <el-table-column prop="materialCode" label="编码" width="140" />
        <el-table-column prop="materialName" label="名称" min-width="200" show-overflow-tooltip />
        <el-table-column prop="baseUnitCode" label="单位" width="100" align="center" />
        <el-table-column label="批次" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isBatchManaged ? 'success' : 'info'" size="small" effect="plain">
              {{ row.isBatchManaged ? '管批次' : '不管' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="效期" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isShelfLifeManaged ? 'warning' : 'info'" size="small" effect="plain">
              {{ row.isShelfLifeManaged ? '管效期' : '不管' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="免检" width="90" align="center">
          <template #default="{ row }">{{ row.isInspectionExempt ? '是' : '否' }}</template>
        </el-table-column>
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
              {{ row.isActive ? '启用' : '停用' }}
            </el-tag>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">没有符合条件的物料，试试清空筛选条件</div>
        </template>
      </el-table>

      <div class="wms-pagination">
        <el-pagination
          v-model:current-page="page"
          v-model:page-size="pageSize"
          :total="total"
          :page-sizes="[20, 50, 100]"
          layout="total, sizes, prev, pager, next"
        />
      </div>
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
