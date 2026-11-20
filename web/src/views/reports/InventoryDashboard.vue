<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { ElMessage } from 'element-plus';
import {
  fetchOnHand,
  fetchDaily,
  fetchPickProgress,
  runReconcile,
  STOCK_STATUS_LABEL,
  STOCK_STATUS_TAG,
  MOVE_TYPE_LABEL,
  type OnHandRow,
  type DailyRow,
  type PickProgressRow,
  type ReconciliationReport
} from '@/api/reports';
import { extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';

const catalog = useCatalogStore();

const loading = ref(false);
const onHandRows = ref<OnHandRow[]>([]);
const dailyRows = ref<DailyRow[]>([]);
const progressRows = ref<PickProgressRow[]>([]);
const report = ref<ReconciliationReport | null>(null);
const reconciling = ref(false);
const days = ref(7);

/** 汇总卡片用的数字：全部来自视图聚合结果，前端不再自己 sum 业务表 */
const totals = computed(() => ({
  onHand: onHandRows.value.reduce((sum, row) => sum + row.onHand, 0),
  allocated: onHandRows.value.reduce((sum, row) => sum + row.allocated, 0),
  available: onHandRows.value.reduce((sum, row) => sum + row.available, 0),
  frozen: onHandRows.value.reduce((sum, row) => sum + row.frozen, 0)
}));

async function load(): Promise<void> {
  loading.value = true;
  try {
    const [onHand, daily, progress] = await Promise.all([
      fetchOnHand(),
      fetchDaily(days.value),
      fetchPickProgress(),
      catalog.ensureLoaded()
    ]);
    onHandRows.value = onHand;
    dailyRows.value = daily;
    progressRows.value = progress;
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载报表失败'));
  } finally {
    loading.value = false;
  }
}

async function reconcile(): Promise<void> {
  reconciling.value = true;
  try {
    report.value = await runReconcile();
    if (report.value.mismatchCount === 0) {
      ElMessage.success('对账通过：余额与流水完全一致');
    } else {
      ElMessage.warning(`发现 ${report.value.mismatchCount} 组差异，请查看下方明细`);
    }
  } catch (error) {
    ElMessage.error(extractMessage(error, '对账失败'));
  } finally {
    reconciling.value = false;
  }
}

function formatPercent(rate: number): number {
  return Math.round(rate * 100);
}

onMounted(load);
</script>

<template>
  <div class="wms-page" v-loading="loading">
    <div class="wms-page__header">
      <h2 class="wms-page__title">库存看板</h2>
      <div class="wms-actions">
        <el-select v-model="days" style="width: 120px" @change="load">
          <el-option label="最近 7 天" :value="7" />
          <el-option label="最近 30 天" :value="30" />
          <el-option label="最近 90 天" :value="90" />
        </el-select>
        <el-button type="primary" :loading="reconciling" @click="reconcile">立即对账</el-button>
      </div>
    </div>

    <!-- 汇总：先看四个数，再决定要不要往下钻 -->
    <div class="wms-cards">
      <div class="wms-card">
        <div class="wms-card__label">现存量</div>
        <div class="wms-card__value wms-num">{{ totals.onHand.toFixed(4) }}</div>
      </div>
      <div class="wms-card">
        <div class="wms-card__label">已分配</div>
        <div class="wms-card__value wms-num">{{ totals.allocated.toFixed(4) }}</div>
      </div>
      <div class="wms-card">
        <div class="wms-card__label">可用量</div>
        <div class="wms-card__value wms-num wms-card__value--accent">{{ totals.available.toFixed(4) }}</div>
      </div>
      <div class="wms-card">
        <div class="wms-card__label">冻结量</div>
        <div class="wms-card__value wms-num">{{ totals.frozen.toFixed(4) }}</div>
      </div>
    </div>

    <div v-if="report" class="wms-panel wms-reconcile">
      <div class="wms-reconcile__head">
        <span>
          对账结果：比对 <b>{{ report.comparedGroups }}</b> 组，
          差异 <b :class="report.mismatchCount === 0 ? 'wms-ok' : 'wms-bad'">{{ report.mismatchCount }}</b> 组
        </span>
        <span class="wms-page__meta">
          余额合计 {{ report.totalOnHand.toFixed(4) }} / 流水合计 {{ report.totalTransactionDelta.toFixed(4) }}
        </span>
      </div>

      <el-table v-if="report.mismatchCount > 0" :data="report.mismatches" class="wms-table" border size="small">
        <el-table-column prop="labelId" label="标签" width="100" align="center" />
        <el-table-column prop="locationId" label="货位" width="100" align="center" />
        <el-table-column label="余额" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.onHand.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="流水累计" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.transactionDelta.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="差额" align="right">
          <template #default="{ row }"><span class="wms-num wms-bad">{{ row.difference.toFixed(4) }}</span></template>
        </el-table-column>
      </el-table>
    </div>

    <div class="wms-panel">
      <h3 class="wms-section-title">库存现存量（物料 × 仓库 × 状态）</h3>
      <el-table :data="onHandRows" class="wms-table" border size="small">
        <el-table-column label="物料" width="200" show-overflow-tooltip>
          <template #default="{ row }">{{ catalog.materialLabel(row.materialId) }}</template>
        </el-table-column>
        <el-table-column label="仓库" width="110" align="center">
          <template #default="{ row }">{{ catalog.warehouseLabel(row.warehouseId) }}</template>
        </el-table-column>
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="STOCK_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ STOCK_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="现存" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.onHand.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="已分配" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.allocated.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="可用" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.available.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column prop="labelCount" label="标签数" width="90" align="center" />
        <el-table-column prop="locationCount" label="货位数" width="90" align="center" />
      </el-table>
    </div>

    <div class="wms-panel">
      <h3 class="wms-section-title">拣货任务进度（按库区）</h3>
      <el-table :data="progressRows" class="wms-table" border size="small">
        <el-table-column prop="zoneId" label="库区" width="90" align="center" />
        <el-table-column prop="status" label="任务状态" width="110" align="center" />
        <el-table-column prop="taskCount" label="任务数" width="90" align="center" />
        <el-table-column label="需求" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.requiredQuantity.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="已拣" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.pickedQuantity.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="完成率" width="200">
          <template #default="{ row }">
            <!-- 完成率用进度条而不是纯数字：一眼看出哪个区落后 -->
            <el-progress :percentage="formatPercent(row.completionRate)" :stroke-width="8" />
          </template>
        </el-table-column>
      </el-table>
    </div>

    <div class="wms-panel">
      <h3 class="wms-section-title">流水日报（最近 {{ days }} 天）</h3>
      <el-table :data="dailyRows" class="wms-table" border size="small" max-height="360">
        <el-table-column label="日期" width="130">
          <template #default="{ row }">{{ row.occurDate.slice(0, 10) }}</template>
        </el-table-column>
        <el-table-column label="物料" width="200" show-overflow-tooltip>
          <template #default="{ row }">{{ catalog.materialLabel(row.materialId) }}</template>
        </el-table-column>
        <el-table-column label="仓库" width="110" align="center">
          <template #default="{ row }">{{ catalog.warehouseLabel(row.warehouseId) }}</template>
        </el-table-column>
        <el-table-column label="类型" width="130" align="center">
          <template #default="{ row }">{{ MOVE_TYPE_LABEL[row.moveType] ?? row.moveType }}</template>
        </el-table-column>
        <el-table-column label="净变动" align="right">
          <template #default="{ row }">
            <!-- 出库是负数，用颜色区分方向而不是加正负号猜 -->
            <span class="wms-num" :class="row.quantityDelta >= 0 ? 'wms-in' : 'wms-out'">
              {{ row.quantityDelta.toFixed(4) }}
            </span>
          </template>
        </el-table-column>
        <el-table-column prop="transactionCount" label="笔数" width="90" align="center" />
      </el-table>
    </div>
  </div>
</template>

<style scoped>
.wms-actions {
  display: flex;
  gap: var(--wms-space-2);
}

.wms-cards {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: var(--wms-space-3);
  margin-bottom: var(--wms-space-3);
}

.wms-card {
  background: var(--wms-bg-surface);
  border-radius: var(--wms-radius-md);
  box-shadow: var(--wms-shadow);
  padding: var(--wms-space-4);
}

.wms-card__label {
  color: var(--wms-text-muted);
  font-size: 12px;
  margin-bottom: var(--wms-space-1);
}

.wms-card__value {
  font-size: 22px;
  line-height: 30px;
  font-weight: 600;
}

.wms-card__value--accent {
  color: var(--wms-primary);
}

.wms-reconcile {
  margin-bottom: var(--wms-space-3);
}

.wms-reconcile__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: var(--wms-space-2);
}

.wms-ok {
  color: var(--wms-success);
}

.wms-bad {
  color: var(--wms-danger);
}

.wms-in {
  color: var(--wms-success);
}

.wms-out {
  color: var(--wms-danger);
}

.wms-section-title {
  margin: 0 0 var(--wms-space-3);
  font-size: 15px;
  line-height: 22px;
  font-weight: 600;
}

.wms-panel + .wms-panel {
  margin-top: var(--wms-space-3);
}
</style>
