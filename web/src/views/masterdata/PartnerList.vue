<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { listPartners } from '@/api/masterData';
import { extractMessage } from '@/api/http';
import { PARTNER_TYPE_LABEL, type PartnerDto } from '@/api/types';

const rows = ref<PartnerDto[]>([]);
const loading = ref(false);
const typeFilter = ref<number | ''>('');

async function load(): Promise<void> {
  loading.value = true;
  try {
    const type = typeFilter.value === '' ? undefined : typeFilter.value;
    rows.value = await listPartners(type);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载往来单位失败'));
  } finally {
    loading.value = false;
  }
}

function reset(): void {
  typeFilter.value = '';
  void load();
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">往来单位</h2>
      <span class="wms-page__meta">共 {{ rows.length }} 条</span>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="typeFilter" placeholder="角色" clearable style="width: 160px">
          <el-option label="供应商" :value="1" />
          <el-option label="客户" :value="2" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
        <el-button @click="reset">重置</el-button>
        <span class="wms-tip">查供应商/客户时会自动包含「两者都是」的单位</span>
      </div>

      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="partnerCode" label="编码" width="150" />
        <el-table-column prop="partnerName" label="名称" min-width="220" show-overflow-tooltip />
        <el-table-column label="角色" width="150" align="center">
          <template #default="{ row }">
            <el-tag type="info" size="small" effect="plain">
              {{ PARTNER_TYPE_LABEL[row.partnerType] ?? row.partnerType }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="contactPerson" label="联系人" width="140" />
        <el-table-column prop="contactPhone" label="电话" width="160" />
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
              {{ row.isActive ? '启用' : '停用' }}
            </el-tag>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">没有符合条件的往来单位</div>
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

/* 提示文案是业务说明，不是装饰；用次要色而不是图标 */
.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  display: flex;
  align-items: center;
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
