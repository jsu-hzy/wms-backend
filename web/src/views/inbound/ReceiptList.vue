<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';
import { ElMessage } from 'element-plus';
import { listReceipts, RECEIPT_STATUS_LABEL, RECEIPT_STATUS_TAG, type ReceiptOrderDto } from '@/api/inbound';
import { extractMessage } from '@/api/http';

const router = useRouter();
const rows = ref<ReceiptOrderDto[]>([]);
const loading = ref(false);
const statusFilter = ref<number | ''>('');

async function load(): Promise<void> {
  loading.value = true;
  try {
    const status = statusFilter.value === '' ? undefined : statusFilter.value;
    rows.value = await listReceipts(status);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载收货单失败'));
  } finally {
    loading.value = false;
  }
}

function openDetail(row: ReceiptOrderDto): void {
  void router.push(`/inbound/receipts/${row.id}`);
}

function reset(): void {
  statusFilter.value = '';
  void load();
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">收货单</h2>
      <span class="wms-page__meta">共 {{ rows.length }} 张</span>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="statusFilter" placeholder="单据状态" clearable style="width: 160px">
          <el-option v-for="(label, code) in RECEIPT_STATUS_LABEL" :key="code" :label="label" :value="Number(code)" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
        <el-button @click="reset">重置</el-button>
      </div>

      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="receiptNo" label="收货单号" width="180" />
        <el-table-column prop="warehouseId" label="仓库" width="100" align="center" />
        <el-table-column prop="supplierId" label="供应商" width="100" align="center">
          <template #default="{ row }">{{ row.supplierId ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="应收合计" width="140" align="right">
          <template #default="{ row }">
            <span class="wms-num">{{ row.totalExpectedQty.toFixed(4) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="明细行" width="100" align="center">
          <template #default="{ row }">{{ row.lines.length }}</template>
        </el-table-column>
        <el-table-column label="状态" width="120" align="center">
          <template #default="{ row }">
            <el-tag :type="RECEIPT_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ RECEIPT_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="到货时间" width="200">
          <template #default="{ row }">{{ row.actualArrivalAt?.replace('T', ' ').slice(0, 19) ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="操作" width="100" fixed="right" align="center">
          <template #default="{ row }">
            <el-button link type="primary" @click="openDetail(row)">打开</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有收货单；收货单由采购/生产/退货业务生成</div>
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
