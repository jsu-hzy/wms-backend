<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { ElMessage, ElMessageBox } from 'element-plus';
import {
  getPlan,
  startPlan,
  recordCount,
  postPlan,
  PLAN_STATUS_LABEL,
  PLAN_STATUS_TAG,
  LINE_STATUS_LABEL,
  type StocktakePlanDto,
  type StocktakeLineDto
} from '@/api/stocktake';
import { extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';

const route = useRoute();
const router = useRouter();
const catalog = useCatalogStore();

const planId = Number(route.params.id);
const plan = ref<StocktakePlanDto | null>(null);
const loading = ref(false);
const busy = ref(false);
const result = ref<{ adjustedLines: number; gainQuantity: number; lossQuantity: number } | null>(null);

/** 实盘输入：以行 Id 为键，初值取已盘数或账面数（盲盘时账面为空） */
const counted = reactive<Record<number, number | undefined>>({});

const flatLines = computed(() => {
  if (!plan.value) return [];
  return plan.value.tasks.flatMap((task) =>
    task.lines.map((line) => ({ task, line }))
  );
});

const canStart = computed(() => plan.value?.status === 1);
const canPost = computed(() => plan.value?.status === 2);

async function load(): Promise<void> {
  loading.value = true;
  try {
    plan.value = await getPlan(planId);

    for (const key of Object.keys(counted)) {
      delete counted[Number(key)];
    }

    for (const task of plan.value.tasks) {
      for (const line of task.lines) {
        counted[line.id] = line.countedQuantity ?? line.bookQuantity ?? undefined;
      }
    }
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载盘点计划失败'));
  } finally {
    loading.value = false;
  }
}

async function saveCount(line: StocktakeLineDto): Promise<void> {
  const value = counted[line.id];
  if (value === undefined || value === null) return;

  try {
    await recordCount(planId, line.id, value);
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '保存实盘数失败'));
    await load();
  }
}

async function doStart(): Promise<void> {
  busy.value = true;
  try {
    await startPlan(planId);
    ElMessage.success('已开始盘点');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '开始失败'));
  } finally {
    busy.value = false;
  }
}

async function doPost(): Promise<void> {
  const remaining = flatLines.value.filter((item) => item.line.countedQuantity === null).length;

  if (remaining > 0) {
    ElMessage.warning(`还有 ${remaining} 行没录实盘数，不能过账`);
    return;
  }

  try {
    await ElMessageBox.confirm(
      '过账后会按实盘数调整库存并写入盘点流水，不可撤销。确认？',
      '盘点过账',
      { type: 'warning', confirmButtonText: '确认过账', cancelButtonText: '再核对一下' }
    );
  } catch {
    return;
  }

  busy.value = true;
  result.value = null;
  try {
    result.value = await postPlan(planId);
    ElMessage.success(
      `过账完成：调整 ${result.value.adjustedLines} 行，盘盈 ${result.value.gainQuantity}，盘亏 ${result.value.lossQuantity}`
    );
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '过账失败'));
  } finally {
    busy.value = false;
  }
}

function varianceOf(line: StocktakeLineDto): number | null {
  const value = counted[line.id];

  // 盲盘时账面数为 null，算不出差异 —— 返回 null 让界面显示「——」，
  // 而不是拿 0 去减（那会凭空造出一个差异）
  if (value === undefined || line.bookQuantity === null) {
    return null;
  }

  return value - line.bookQuantity;
}

function varianceText(line: StocktakeLineDto): string {
  const variance = varianceOf(line);
  return variance === null ? '——' : variance.toFixed(4);
}

function varianceClass(line: StocktakeLineDto): string {
  const variance = varianceOf(line);

  if (variance === null) return '';

  return variance > 0 ? 'wms-in' : variance < 0 ? 'wms-out' : 'wms-none';
}

onMounted(async () => {
  await Promise.all([load(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page" v-loading="loading">
    <div class="wms-page__header">
      <div class="wms-title-group">
        <el-button link @click="router.push('/inventory/stocktake')">← 返回</el-button>
        <h2 class="wms-page__title">盘点 {{ plan?.planNo ?? '' }}</h2>
        <el-tag v-if="plan" :type="PLAN_STATUS_TAG[plan.status] ?? 'info'" size="small">
          {{ PLAN_STATUS_LABEL[plan.status] ?? plan.status }}
        </el-tag>
        <el-tag v-if="plan?.blindCount" type="warning" size="small" effect="plain">盲盘</el-tag>
      </div>

      <div class="wms-actions">
        <span v-if="plan" class="wms-page__meta">已盘 {{ plan.countedLines }} / {{ plan.totalLines }}，差异 {{ plan.varianceLines }} 行</span>
        <el-button v-if="canStart" type="primary" :loading="busy" @click="doStart">开始盘点</el-button>
        <el-button v-if="canPost" type="danger" :loading="busy" @click="doPost">提交过账</el-button>
      </div>
    </div>

    <el-alert
      v-if="result"
      type="success"
      show-icon
      :closable="false"
      :title="`盘盈 ${result.gainQuantity}，盘亏 ${result.lossQuantity}，调整 ${result.adjustedLines} 行`"
      class="wms-result"
    />

    <el-alert
      v-if="plan && plan.blindCount"
      type="warning"
      show-icon
      :closable="false"
      title="盲盘模式：账面数已隐藏，请按实物录数"
      class="wms-result"
    />

    <div class="wms-panel">
      <el-table :data="flatLines" class="wms-table" border size="small" max-height="560">
        <el-table-column label="任务" width="150">
          <template #default="{ row }">{{ row.task.taskNo }}</template>
        </el-table-column>
        <el-table-column label="库区" width="100" align="center">
          <template #default="{ row }">{{ catalog.zoneLabel(row.task.zoneId) }}</template>
        </el-table-column>
        <el-table-column label="物料" width="200" show-overflow-tooltip>
          <template #default="{ row }">{{ catalog.materialLabel(row.line.materialId) }}</template>
        </el-table-column>
        <el-table-column label="货位" width="120" align="center">
          <template #default="{ row }">{{ catalog.locationLabel(row.line.locationId) }}</template>
        </el-table-column>
        <el-table-column label="批次" width="120">
          <template #default="{ row }">{{ row.line.batchNo ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="账面" width="120" align="right">
          <template #default="{ row }">
            <span class="wms-num">{{ row.line.bookQuantity === null ? '——' : row.line.bookQuantity.toFixed(4) }}</span>
          </template>
        </el-table-column>

        <el-table-column label="实盘数量" width="170" align="center">
          <template #default="{ row }">
            <el-input-number
              v-model="counted[row.line.id]"
              :min="0"
              :precision="4"
              :step="1"
              size="small"
              controls-position="right"
              :disabled="plan?.status === 3"
              @change="saveCount(row.line)"
            />
          </template>
        </el-table-column>

        <el-table-column label="差异" width="120" align="right">
          <template #default="{ row }">
            <span class="wms-num" :class="varianceClass(row.line)">
              {{ varianceText(row.line) }}
            </span>
          </template>
        </el-table-column>

        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="row.line.status === 5 ? 'success' : row.line.status === 2 ? 'warning' : 'info'">
              {{ LINE_STATUS_LABEL[row.line.status] ?? row.line.status }}
            </el-tag>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">该计划没有盘点行</div>
        </template>
      </el-table>
    </div>
  </div>
</template>

<style scoped>
.wms-title-group {
  display: flex;
  align-items: center;
  gap: var(--wms-space-2);
}

.wms-actions {
  display: flex;
  align-items: center;
  gap: var(--wms-space-2);
}

.wms-page__meta {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-result {
  margin-bottom: var(--wms-space-3);
}

.wms-in {
  color: var(--wms-success);
}

.wms-out {
  color: var(--wms-danger);
}

.wms-none {
  color: var(--wms-text-muted);
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
