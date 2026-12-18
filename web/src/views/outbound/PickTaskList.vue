<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import {
  listPickTasks,
  claimTask,
  startPicking,
  scanTask,
  submitTask,
  PICK_STATUS_LABEL,
  PICK_STATUS_TAG,
  type PickTaskDto
} from '@/api/outbound';
import { extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';
import DataTable from '@/components/DataTable.vue';
import type { Column } from '@/core/table';
import { formatQty } from '@/core/format';

const catalog = useCatalogStore();
const rows = ref<PickTaskDto[]>([]);
const loading = ref(false);
const statusFilter = ref<number | ''>('');
const busyId = ref<number | null>(null);

const claimDialog = ref(false);
const scanDialog = ref(false);
const current = ref<PickTaskDto | null>(null);
const form = reactive({ quantity: 0 });

const statusOptions = computed(() =>
  Object.entries(PICK_STATUS_LABEL).map(([code, label]) => ({ code: Number(code), label }))
);

const columns: Column<PickTaskDto>[] = [
  { key: 'taskNo', label: '任务号', prop: 'taskNo', width: 170 },
  { key: 'requisitionNo', label: '要料单', prop: 'requisitionNo', width: 170 },
  { key: 'zone', label: '库区', width: 100, align: 'center', text: (row) => catalog.zoneLabel(row.zoneId) },
  { key: 'material', label: '物料', width: 200, tooltip: true, text: (row) => catalog.materialLabel(row.materialId) },
  { key: 'required', label: '需求', width: 120, align: 'right', num: (row) => formatQty(row.requiredQuantity) },
  { key: 'picked', label: '已拣', width: 120, align: 'right', num: (row) => formatQty(row.pickedQuantity) },
  {
    key: 'status',
    label: '状态',
    width: 110,
    align: 'center',
    tag: (row) => ({ text: PICK_STATUS_LABEL[row.status] ?? String(row.status), type: PICK_STATUS_TAG[row.status] ?? 'info' })
  },
  { key: 'actions', label: '操作', width: 200, align: 'center', fixed: 'right', slot: 'actions' }
];

async function load(): Promise<void> {
  loading.value = true;
  try {
    const status = statusFilter.value === '' ? undefined : statusFilter.value;
    rows.value = await listPickTasks(status);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载拣货任务失败'));
  } finally {
    loading.value = false;
  }
}

function openClaim(task: PickTaskDto): void {
  current.value = task;
  claimDialog.value = true;
}

function openScan(task: PickTaskDto): void {
  current.value = task;
  // 默认填剩余待拣量：现场多数情况是一次拣完，减少输入
  form.quantity = Number((task.requiredQuantity - task.pickedQuantity).toFixed(4));
  scanDialog.value = true;
}

async function doClaim(): Promise<void> {
  if (!current.value) return;
  busyId.value = current.value.id;
  try {
    await claimTask(current.value.id);
    claimDialog.value = false;
    ElMessage.success('已领取');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '领取失败'));
  } finally {
    busyId.value = null;
  }
}

async function doStart(task: PickTaskDto): Promise<void> {
  busyId.value = task.id;
  try {
    await startPicking(task.id);
    ElMessage.success('已开始拣货');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '开始拣货失败'));
  } finally {
    busyId.value = null;
  }
}

async function doScan(): Promise<void> {
  if (!current.value) return;
  busyId.value = current.value.id;
  try {
    await scanTask(current.value.id, form.quantity);
    scanDialog.value = false;
    ElMessage.success('已记录拣货数量');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '扫码失败'));
  } finally {
    busyId.value = null;
  }
}

async function doSubmit(task: PickTaskDto): Promise<void> {
  try {
    await ElMessageBox.confirm(
      '提交后会扣减库存并写流水，且不可撤销。确认提交？',
      '提交拣货',
      { type: 'warning', confirmButtonText: '确认提交', cancelButtonText: '再检查一下' }
    );
  } catch {
    return;
  }

  busyId.value = task.id;
  try {
    await submitTask(task.id);
    ElMessage.success('已提交，等待发货');
    await load();
  } catch (error) {
    // 扣减失败（如并发冲突）会以 422 返回，提示文案来自后端
    ElMessage.error(extractMessage(error, '提交失败'));
  } finally {
    busyId.value = null;
  }
}

onMounted(async () => {
  await Promise.all([load(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">拣货任务</h2>
      <span class="wms-page__meta">共 {{ rows.length }} 条</span>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="statusFilter" placeholder="任务状态" clearable style="width: 160px">
          <el-option v-for="item in statusOptions" :key="item.code" :label="item.label" :value="item.code" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
      </div>

      <DataTable
        :columns="columns"
        :rows="rows"
        :loading="loading"
        empty-text="没有符合条件的拣货任务"
      >
        <template #actions="{ row }">
          <el-button
            v-if="row.status === 1"
            link
            type="primary"
            :loading="busyId === row.id"
            @click="openClaim(row)"
          >领取</el-button>
          <el-button
            v-else-if="row.status === 2"
            link
            type="primary"
            :loading="busyId === row.id"
            @click="doStart(row)"
          >开始拣货</el-button>
          <template v-else-if="row.status === 3">
            <el-button link type="primary" :loading="busyId === row.id" @click="openScan(row)">扫码</el-button>
            <el-button link type="success" :loading="busyId === row.id" @click="doSubmit(row)">提交</el-button>
          </template>
          <span v-else class="wms-done">—</span>
        </template>
      </DataTable>
    </div>

    <el-dialog v-model="claimDialog" title="领取任务" width="380px">
      <el-form label-width="88px">
        <div class="wms-tip">操作人取自当前登录账号，不需要手填。</div>
      </el-form>
      <template #footer>
        <el-button @click="claimDialog = false">取消</el-button>
        <el-button type="primary" :loading="busyId !== null" @click="doClaim">确定</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="scanDialog" title="扫码拣货" width="380px">
      <el-form label-width="88px">
        <el-form-item label="拣货数量">
          <el-input-number v-model="form.quantity" :min="0" :precision="4" :step="1" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="scanDialog = false">取消</el-button>
        <el-button type="primary" :loading="busyId !== null" @click="doScan">确定</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
/* 两个动作弹窗里的说明文字，仅本页使用 */
.wms-tip {
  padding-left: 88px;
}
</style>
