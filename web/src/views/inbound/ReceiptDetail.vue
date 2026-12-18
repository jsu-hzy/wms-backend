<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { ElMessage } from 'element-plus';
import {
  getReceipt,
  receiveLine,
  startInspection,
  submitInspection,
  putawayLine,
  RECEIPT_STATUS_LABEL,
  RECEIPT_STATUS_TAG,
  LINE_STATUS_LABEL,
  LINE_STATUS_TAG,
  type ReceiptOrderDto,
  type ReceiptOrderLineDto
} from '@/api/inbound';
import { locationApi } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';

const catalog = useCatalogStore();

const route = useRoute();
const router = useRouter();

const receiptId = Number(route.params.id);
const receipt = ref<ReceiptOrderDto | null>(null);
const locations = ref<{ id: number; locationCode: string }[]>([]);
const loading = ref(false);
const submitting = ref(false);

const dialogVisible = ref(false);
const dialogKind = ref<'receive' | 'inspect' | 'putaway'>('receive');
const currentLine = ref<ReceiptOrderLineDto | null>(null);
const fieldErrors = ref<Record<string, string[]>>({});

const form = reactive({
  receivedQuantity: 0,
  rejectedQuantity: 0,
  batchNo: '',
  qualifiedQuantity: 0,
  unqualifiedQuantity: 0,
  targetLocationId: undefined as number | undefined
});

const title = computed(() => {
  if (!receipt.value) return '收货单';
  return `收货单 ${receipt.value.receiptNo}`;
});

async function load(): Promise<void> {
  loading.value = true;
  try {
    receipt.value = await getReceipt(receiptId);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载收货单失败'));
  } finally {
    loading.value = false;
  }
}

async function loadLocations(): Promise<void> {
  try {
    // 上架目标只列正式货位：收货暂存位不能再作为上架目标
    locations.value = await locationApi.list();
  } catch {
    locations.value = [];
  }
}

function openDialog(kind: 'receive' | 'inspect' | 'putaway', line: ReceiptOrderLineDto): void {
  dialogKind.value = kind;
  currentLine.value = line;
  fieldErrors.value = {};

  form.receivedQuantity = line.expectedQuantity;
  form.rejectedQuantity = 0;
  form.batchNo = line.batchNo ?? '';
  form.qualifiedQuantity = line.receivedQuantity - line.rejectedQuantity;
  form.unqualifiedQuantity = 0;
  form.targetLocationId = undefined;

  dialogVisible.value = true;
}

async function submitDialog(): Promise<void> {
  if (!currentLine.value) return;

  submitting.value = true;
  fieldErrors.value = {};

  try {
    const lineNumber = currentLine.value.lineNumber;
    let successMessage = '操作成功';

    if (dialogKind.value === 'receive') {
      await receiveLine(receiptId, {
        lineNumber,
        receivedQuantity: form.receivedQuantity,
        rejectedQuantity: form.rejectedQuantity,
        batchNo: form.batchNo || null
      });
    } else if (dialogKind.value === 'inspect') {
      await submitInspection(receiptId, lineNumber, form.qualifiedQuantity, form.unqualifiedQuantity);
    } else {
      if (!form.targetLocationId) {
        ElMessage.warning('请选择上架目标货位');
        return;
      }
      const result = await putawayLine(receiptId, lineNumber, form.targetLocationId);
      successMessage = `上架成功：${result.taskNo}（${result.quantity}）`;
    }

    dialogVisible.value = false;
    ElMessage.success(successMessage);
    await load();
  } catch (error) {
    // 422 的字段级错误就地显示在弹窗里，整体提示放顶部
    fieldErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '操作失败'));
  } finally {
    submitting.value = false;
  }
}

async function beginInspection(line: ReceiptOrderLineDto): Promise<void> {
  try {
    await startInspection(receiptId, line.lineNumber);
    ElMessage.success('已开始质检');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '开始质检失败'));
  }
}

function back(): void {
  void router.push('/inbound/receipts');
}

onMounted(async () => {
  await Promise.all([load(), loadLocations(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <div class="wms-title-group">
        <el-button link @click="back">← 返回</el-button>
        <h2 class="wms-page__title">{{ title }}</h2>
        <el-tag v-if="receipt" :type="RECEIPT_STATUS_TAG[receipt.status] ?? 'info'" size="small">
          {{ RECEIPT_STATUS_LABEL[receipt.status] ?? receipt.status }}
        </el-tag>
      </div>
      <span class="wms-page__meta" v-if="receipt">应收合计 {{ receipt.totalExpectedQty.toFixed(4) }}</span>
    </div>

    <div class="wms-panel" v-loading="loading">
      <el-descriptions v-if="receipt" :column="4" border size="small">
        <el-descriptions-item label="单号">{{ receipt.receiptNo }}</el-descriptions-item>
        <el-descriptions-item label="仓库">{{ catalog.warehouseLabel(receipt.warehouseId) }}</el-descriptions-item>
        <el-descriptions-item label="供应商">{{ receipt.supplierId ?? '—' }}</el-descriptions-item>
        <el-descriptions-item label="到货时间">
          {{ receipt.actualArrivalAt?.replace('T', ' ').slice(0, 19) ?? '—' }}
        </el-descriptions-item>
      </el-descriptions>

      <el-table v-if="receipt" :data="receipt.lines" class="wms-table wms-lines" border>
        <el-table-column prop="lineNumber" label="行" width="60" align="center" />
        <el-table-column label="物料" width="200" show-overflow-tooltip>
          <template #default="{ row }">{{ catalog.materialLabel(row.materialId) }}</template>
        </el-table-column>
        <el-table-column prop="unitCode" label="单位" width="80" align="center" />
        <el-table-column label="应收" width="110" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.expectedQuantity.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="实收" width="110" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.receivedQuantity.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column label="拒收" width="110" align="right">
          <template #default="{ row }"><span class="wms-num">{{ row.rejectedQuantity.toFixed(4) }}</span></template>
        </el-table-column>
        <el-table-column prop="batchNo" label="批次" width="140">
          <template #default="{ row }">{{ row.batchNo ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="行状态" width="110" align="center">
          <template #default="{ row }">
            <el-tag :type="LINE_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ LINE_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>

        <!-- 按行状态给出唯一可执行的下一步：不做"一堆灰按钮"，避免点错 -->
        <el-table-column label="下一步" width="160" align="center" fixed="right">
          <template #default="{ row }">
            <el-button v-if="row.status === 1" link type="primary" @click="openDialog('receive', row)">点收</el-button>
            <el-button v-else-if="row.status === 2" link type="primary" @click="beginInspection(row)">开始质检</el-button>
            <el-button v-else-if="row.status === 3" link type="primary" @click="openDialog('inspect', row)">提交质检</el-button>
            <el-button v-else-if="row.status === 4" link type="primary" @click="openDialog('putaway', row)">上架</el-button>
            <span v-else class="wms-done">已终结</span>
          </template>
        </el-table-column>
      </el-table>
    </div>

    <el-dialog v-model="dialogVisible" width="420px" :title="dialogKind === 'receive' ? '点收' : dialogKind === 'inspect' ? '提交质检' : '上架'">
      <el-form label-width="96px">
        <template v-if="dialogKind === 'receive'">
          <el-form-item label="实收数量">
            <el-input-number v-model="form.receivedQuantity" :min="0" :precision="4" :step="1" />
          </el-form-item>
          <div v-for="msg in fieldErrors.receivedQuantity ?? []" :key="msg" class="wms-field-error">{{ msg }}</div>

          <el-form-item label="拒收数量">
            <el-input-number v-model="form.rejectedQuantity" :min="0" :precision="4" :step="1" />
          </el-form-item>
          <el-form-item label="批次号">
            <el-input v-model="form.batchNo" placeholder="管批次的物料必填" />
          </el-form-item>
        </template>

        <template v-else-if="dialogKind === 'inspect'">
          <el-form-item label="合格数量">
            <el-input-number v-model="form.qualifiedQuantity" :min="0" :precision="4" />
          </el-form-item>
          <el-form-item label="不合格数量">
            <el-input-number v-model="form.unqualifiedQuantity" :min="0" :precision="4" />
          </el-form-item>
          <div class="wms-tip">合格 + 不合格 必须等于「实收 − 拒收」，否则后端会拒绝</div>
        </template>

        <template v-else>
          <el-form-item label="目标货位">
            <el-select v-model="form.targetLocationId" placeholder="选择正式货位" style="width: 100%">
              <el-option v-for="loc in locations" :key="loc.id" :label="loc.locationCode" :value="loc.id" />
            </el-select>
          </el-form-item>
          <div class="wms-tip">上架会把货从收货暂存位移到所选货位，并写两条库存流水</div>
        </template>
      </el-form>

      <template #footer>
        <el-button @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitDialog">确定</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.wms-title-group {
  display: flex;
  align-items: center;
  gap: var(--wms-space-2);
}

.wms-page__meta {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-lines {
  margin-top: var(--wms-space-4);
}

.wms-done {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  padding-left: 96px;
}

.wms-field-error {
  color: var(--wms-danger);
  font-size: 12px;
  padding-left: 96px;
  margin-bottom: var(--wms-space-2);
}
</style>
