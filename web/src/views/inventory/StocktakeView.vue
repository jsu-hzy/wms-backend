<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import { listBalances, postStocktake, type BalanceDto } from '@/api/inventory';
import { listWarehouses } from '@/api/masterData';
import { extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';
import { STOCK_STATUS_LABEL, STOCK_STATUS_TAG } from '@/api/reports';

const catalog = useCatalogStore();

const rows = ref<BalanceDto[]>([]);
const warehouses = ref<{ id: number; warehouseCode: string; isVirtual: boolean }[]>([]);
const loading = ref(false);
const submitting = ref(false);
const warehouseId = ref<number>();
const result = ref<{ adjustedLines: number; gainQuantity: number; lossQuantity: number } | null>(null);

/** 实盘数量：以余额 Id 为键，默认等于账面现存量（未盘的行不提交） */
const counted = reactive<Record<number, number>>({});

function defaultSourceNo(): string {
  const now = new Date();
  const pad = (value: number) => String(value).padStart(2, '0');
  return `ST-${String(now.getFullYear()).slice(2)}${pad(now.getMonth() + 1)}${pad(now.getDate())}${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
}

const sourceNo = ref(defaultSourceNo());

const physicalWarehouses = computed(() => warehouses.value.filter((item) => !item.isVirtual));

/** 只提交有差异的行：没盘的货不该被"顺带"写成实盘等于账面 */
const diffLines = computed(() =>
  rows.value
    .filter((row) => counted[row.id] !== undefined && Math.abs(counted[row.id] - row.onHand) > 1e-9)
    .map((row) => ({
      balanceId: row.id,
      countedQuantity: counted[row.id],
      remark: `账面 ${row.onHand.toFixed(4)} → 实盘 ${counted[row.id].toFixed(4)}`
    }))
);

async function load(): Promise<void> {
  loading.value = true;
  // 注意：这里不清 result。过账成功后要紧接一次 load() 刷新余额，
  // 如果在这里清空，成功提示会在同一帧内被抹掉 —— 用户以为没生效，重复点过账。
  try {
    rows.value = await listBalances(warehouseId.value);

    // 重置输入：默认填入账面数，避免上一次的输入串到新数据上
    for (const key of Object.keys(counted)) {
      delete counted[Number(key)];
    }
    for (const row of rows.value) {
      counted[row.id] = row.onHand;
    }
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载库存余额失败'));
  } finally {
    loading.value = false;
  }
}

async function submit(): Promise<void> {
  if (diffLines.value.length === 0) {
    ElMessage.warning('没有差异行可提交：实盘数量与账面一致');
    return;
  }

  try {
    await ElMessageBox.confirm(
      `将提交 ${diffLines.value.length} 行差异并调整库存，过账后不可撤销。确认？`,
      '盘点过账',
      { type: 'warning', confirmButtonText: '确认过账', cancelButtonText: '再核对一下' }
    );
  } catch {
    return;
  }

  submitting.value = true;
  result.value = null;
  try {
    result.value = await postStocktake(sourceNo.value, diffLines.value);
    ElMessage.success(
      `过账完成：调整 ${result.value.adjustedLines} 行，盘盈 ${result.value.gainQuantity}，盘亏 ${result.value.lossQuantity}`
    );
    sourceNo.value = defaultSourceNo();
    await load();
  } catch (error) {
    // 后端会拦"盘亏后现存量小于已分配"这类情况，提示直接用它给的文案
    ElMessage.error(extractMessage(error, '过账失败'));
  } finally {
    submitting.value = false;
  }
}

function resetRow(row: BalanceDto): void {
  counted[row.id] = row.onHand;
}

onMounted(async () => {
  try {
    warehouses.value = await listWarehouses();
    warehouseId.value = physicalWarehouses.value[0]?.id;
  } catch {
    // 仓库加载失败时保持空筛选（列出全部仓库）
  }

  await Promise.all([load(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">库存盘点</h2>
      <span class="wms-page__meta">只提交有差异的行；账面数由系统带出</span>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="warehouseId" placeholder="全部仓库" clearable style="width: 200px" @change="load">
          <el-option
            v-for="wh in physicalWarehouses"
            :key="wh.id"
            :label="wh.warehouseCode"
            :value="wh.id"
          />
        </el-select>
        <el-button type="primary" @click="load">刷新余额</el-button>

        <el-input v-model="sourceNo" placeholder="盘点单号" style="width: 220px; margin-left: auto" />
        <el-button type="danger" :loading="submitting" @click="submit">
          提交过账（{{ diffLines.length }} 行差异）
        </el-button>
      </div>

      <el-alert
        v-if="result"
        type="success"
        :closable="false"
        show-icon
        :title="`盘盈 ${result.gainQuantity}，盘亏 ${result.lossQuantity}，调整 ${result.adjustedLines} 行`"
        class="wms-result"
      />

      <el-table v-loading="loading" :data="rows" class="wms-table" border size="small">
        <el-table-column label="物料" width="200" show-overflow-tooltip>
          <template #default="{ row }">{{ catalog.materialLabel(row.materialId) }}</template>
        </el-table-column>
        <el-table-column prop="locationId" label="货位" width="80" align="center" />
        <el-table-column prop="batchNo" label="批次" width="130">
          <template #default="{ row }">{{ row.batchNo ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="状态" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="STOCK_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ STOCK_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="账面现存" width="130" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.onHand.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="已分配" width="120" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.allocated.toFixed(4) }}</span></template>
        </el-table-column>

        <el-table-column label="实盘数量" width="180" align="center">
          <template #default="{ row }">
            <el-input-number
              v-model="counted[row.id]"
              :min="0"
              :precision="4"
              :step="1"
              size="small"
              controls-position="right"
            />
          </template>
        </el-table-column>

        <el-table-column label="差异" width="130" align="right">
          <template #default="{ row }">
            <!-- 差异用颜色区分方向：盘盈绿、盘亏红、无差异灰 -->
            <span
              class="wms-num"
              :class="{
                'wms-in': (counted[row.id] ?? row.onHand) - row.onHand > 0,
                'wms-out': (counted[row.id] ?? row.onHand) - row.onHand < 0,
                'wms-none': (counted[row.id] ?? row.onHand) - row.onHand === 0
              }"
            >
              {{ ((counted[row.id] ?? row.onHand) - row.onHand).toFixed(4) }}
            </span>
          </template>
        </el-table-column>

        <el-table-column label="操作" width="90" align="center" fixed="right">
          <template #default="{ row }">
            <el-button link @click="resetRow(row)">复原</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">该仓库没有库存余额</div>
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
