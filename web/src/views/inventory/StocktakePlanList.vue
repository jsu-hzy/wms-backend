<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { useRouter } from 'vue-router';
import { ElMessage } from 'element-plus';
import {
  listPlans,
  createPlan,
  PLAN_STATUS_LABEL,
  PLAN_STATUS_TAG,
  type StocktakePlanDto
} from '@/api/stocktake';
import { listWarehouses } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';

const catalog = useCatalogStore();

const router = useRouter();
const rows = ref<StocktakePlanDto[]>([]);
const warehouses = ref<{ id: number; warehouseCode: string; isVirtual: boolean }[]>([]);
const loading = ref(false);
const statusFilter = ref<number | ''>('');

const createVisible = ref(false);
const submitting = ref(false);
const fieldErrors = ref<Record<string, string[]>>({});

function defaultNo(): string {
  const now = new Date();
  const pad = (value: number) => String(value).padStart(2, '0');
  return `ST-${String(now.getFullYear()).slice(2)}${pad(now.getMonth() + 1)}${pad(now.getDate())}${pad(now.getHours())}${pad(now.getMinutes())}`;
}

const form = reactive({
  planNo: defaultNo(),
  planName: '月末盘点',
  warehouseId: 1 as number | undefined,
  plannedDate: new Date().toISOString().slice(0, 10),
  blindCount: false
});

const physicalWarehouses = computed(() => warehouses.value.filter((item) => !item.isVirtual));

async function load(): Promise<void> {
  loading.value = true;
  try {
    const status = statusFilter.value === '' ? undefined : statusFilter.value;
    rows.value = await listPlans(status);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载盘点计划失败'));
  } finally {
    loading.value = false;
  }
}

function openCreate(): void {
  form.planNo = defaultNo();
  form.planName = '月末盘点';
  form.warehouseId = physicalWarehouses.value[0]?.id ?? 1;
  form.plannedDate = new Date().toISOString().slice(0, 10);
  form.blindCount = false;
  fieldErrors.value = {};
  createVisible.value = true;
}

async function submitCreate(): Promise<void> {
  if (!form.warehouseId) {
    ElMessage.warning('请选择盘点仓库');
    return;
  }

  submitting.value = true;
  try {
    const id = await createPlan({
      planNo: form.planNo,
      planName: form.planName || null,
      warehouseId: form.warehouseId,
      plannedDate: form.plannedDate,
      blindCount: form.blindCount,
      stocktakeMode: 2
    });

    createVisible.value = false;
    ElMessage.success('盘点计划已生成（已按当前账面打快照）');
    await router.push(`/inventory/stocktake/${id}`);
  } catch (error) {
    fieldErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '建计划失败'));
  } finally {
    submitting.value = false;
  }
}

function openDetail(row: StocktakePlanDto): void {
  void router.push(`/inventory/stocktake/${row.id}`);
}

onMounted(async () => {
  try {
    warehouses.value = await listWarehouses();
  } catch {
    // 仓库加载失败只影响建计划的下拉
  }
  await Promise.all([load(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">盘点计划</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ rows.length }} 张</span>
        <el-button type="primary" @click="openCreate">新建盘点计划</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="statusFilter" placeholder="计划状态" clearable style="width: 160px">
          <el-option v-for="(label, code) in PLAN_STATUS_LABEL" :key="code" :label="label" :value="Number(code)" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
      </div>

      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="planNo" label="计划单号" width="180" />
        <el-table-column prop="planName" label="名称" min-width="140">
          <template #default="{ row }">{{ row.planName ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="仓库" width="110" align="center">
          <template #default="{ row }">{{ catalog.warehouseLabel(row.warehouseId) }}</template>
        </el-table-column>
        <el-table-column label="计划日期" width="130" align="center">
          <template #default="{ row }">{{ row.plannedDate }}</template>
        </el-table-column>
        <el-table-column label="进度" width="160" align="center">
          <template #default="{ row }">{{ row.countedLines }} / {{ row.totalLines }}</template>
        </el-table-column>
        <el-table-column label="差异行" width="100" align="center">
          <template #default="{ row }">
            <span :class="row.varianceLines > 0 ? 'wms-bad' : ''">{{ row.varianceLines }}</span>
          </template>
        </el-table-column>
        <el-table-column label="盲盘" width="80" align="center">
          <template #default="{ row }">{{ row.blindCount ? '是' : '否' }}</template>
        </el-table-column>
        <el-table-column label="状态" width="110" align="center">
          <template #default="{ row }">
            <el-tag :type="PLAN_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ PLAN_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="90" fixed="right" align="center">
          <template #default="{ row }">
            <el-button link type="primary" @click="openDetail(row)">打开</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有盘点计划，点右上角新建（会按当前账面生成快照）</div>
        </template>
      </el-table>
    </div>

    <el-dialog v-model="createVisible" title="新建盘点计划" width="520px">
      <el-form label-width="96px">
        <el-form-item label="计划单号">
          <el-input v-model="form.planNo" />
        </el-form-item>
        <el-form-item label="计划名称">
          <el-input v-model="form.planName" />
        </el-form-item>
        <el-form-item label="盘点仓库">
          <el-select v-model="form.warehouseId" style="width: 240px">
            <el-option
              v-for="wh in physicalWarehouses"
              :key="wh.id"
              :label="wh.warehouseCode"
              :value="wh.id"
            />
          </el-select>
        </el-form-item>
        <el-form-item label="计划日期">
          <el-date-picker v-model="form.plannedDate" type="date" value-format="YYYY-MM-DD" />
        </el-form-item>
        <el-form-item label="盲盘">
          <el-switch v-model="form.blindCount" />
          <span class="wms-tip">盲盘不显示账面数，防止照着账面抄</span>
        </el-form-item>
        <div class="wms-tip">建计划时会按当前账面生成快照，之后库存怎么变，差异都按快照算</div>
      </el-form>

      <template #footer>
        <el-button @click="createVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitCreate">生成快照</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.wms-actions {
  display: flex;
  align-items: center;
  gap: var(--wms-space-3);
}

.wms-page__meta {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-bad {
  color: var(--wms-danger);
  font-weight: 600;
}

.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
