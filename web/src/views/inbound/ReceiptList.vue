<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { useRouter } from 'vue-router';
import { ElMessage } from 'element-plus';
import {
  listReceipts,
  createReceipt,
  RECEIPT_STATUS_LABEL,
  RECEIPT_STATUS_TAG,
  type ReceiptOrderDto
} from '@/api/inbound';
import { listMaterials, listPartners, listWarehouses, type MaterialListItem, type PartnerDto } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';

const catalog = useCatalogStore();

const router = useRouter();

const rows = ref<ReceiptOrderDto[]>([]);
const materials = ref<MaterialListItem[]>([]);
const partners = ref<PartnerDto[]>([]);
const warehouses = ref<{ id: number; warehouseCode: string; isVirtual: boolean }[]>([]);
const loading = ref(false);
const statusFilter = ref<number | ''>('');

const createVisible = ref(false);
const submitting = ref(false);
const fieldErrors = ref<Record<string, string[]>>({});

/** 来源类型：1 采购 2 生产 3 退货（与后端 ReceiptSourceType 对齐） */
const SOURCE_TYPE_LABEL: Record<number, string> = {
  1: '采购收货',
  2: '生产入库',
  3: '退货入库'
};

function defaultNo(): string {
  const now = new Date();
  const pad = (value: number) => String(value).padStart(2, '0');
  return `RC-${String(now.getFullYear()).slice(2)}${pad(now.getMonth() + 1)}${pad(now.getDate())}${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
}

const form = reactive({
  receiptNo: defaultNo(),
  warehouseId: 1 as number | undefined,
  sourceType: 1,
  supplierId: undefined as number | undefined,
  expectedArrivalDate: '' as string,
  remark: '',
  lines: [{ materialId: undefined as number | undefined, unitCode: '', expectedQuantity: 1 }]
});

const physicalWarehouses = computed(() => warehouses.value.filter((w) => !w.isVirtual));

/** 采购收货必须带供应商：没有供应商，短装与拒收都找不到人追责 */
const supplierRequired = computed(() => form.sourceType === 1);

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

async function loadLookups(): Promise<void> {
  try {
    const [materialList, partnerList, warehouseList] = await Promise.all([
      listMaterials(),
      listPartners(1),
      listWarehouses()
    ]);
    materials.value = materialList;
    partners.value = partnerList;
    warehouses.value = warehouseList;
  } catch {
    // 主数据失败只影响建单下拉，不阻断列表
  }
}

function openCreate(): void {
  form.receiptNo = defaultNo();
  form.warehouseId = physicalWarehouses.value[0]?.id ?? 1;
  form.sourceType = 1;
  form.supplierId = undefined;
  form.expectedArrivalDate = '';
  form.remark = '';
  form.lines = [{ materialId: undefined, unitCode: '', expectedQuantity: 1 }];
  fieldErrors.value = {};
  createVisible.value = true;
}

function addLine(): void {
  form.lines.push({ materialId: undefined, unitCode: '', expectedQuantity: 1 });
}

function removeLine(index: number): void {
  if (form.lines.length === 1) {
    ElMessage.warning('至少要有一行明细');
    return;
  }
  form.lines.splice(index, 1);
}

function onMaterialChange(index: number, materialId: number): void {
  const material = materials.value.find((item) => item.id === materialId);
  form.lines[index].unitCode = material?.baseUnitCode ?? '';
}

function onSourceTypeChange(): void {
  // 切到生产/退货时清空供应商，避免把上一次选的供应商带到不该有的来源里
  if (form.sourceType !== 1) {
    form.supplierId = undefined;
  }
}

async function submitCreate(): Promise<void> {
  fieldErrors.value = {};

  if (supplierRequired.value && !form.supplierId) {
    ElMessage.warning('采购收货必须选择供应商');
    return;
  }

  if (form.lines.some((line) => !line.materialId || line.expectedQuantity <= 0)) {
    ElMessage.warning('每行都要选择物料且应收数量大于 0');
    return;
  }

  submitting.value = true;
  try {
    await createReceipt({
      receiptNo: form.receiptNo,
      warehouseId: form.warehouseId!,
      sourceType: form.sourceType,
      supplierId: form.supplierId ?? null,
      expectedArrivalDate: form.expectedArrivalDate || null,
      remark: form.remark || null,
      lines: form.lines.map((line) => ({
        materialId: line.materialId!,
        unitCode: line.unitCode,
        expectedQuantity: line.expectedQuantity
      }))
    });

    createVisible.value = false;
    ElMessage.success('收货单已创建');
    await load();
  } catch (error) {
    fieldErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '建单失败'));
  } finally {
    submitting.value = false;
  }
}

function openDetail(row: ReceiptOrderDto): void {
  void router.push(`/inbound/receipts/${row.id}`);
}

function reset(): void {
  statusFilter.value = '';
  void load();
}

onMounted(async () => {
  await Promise.all([load(), loadLookups(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">收货单</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ rows.length }} 张</span>
        <el-button type="primary" @click="openCreate">新建收货单</el-button>
      </div>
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
        <el-table-column prop="receiptNo" label="收货单号" width="200" />
        <el-table-column label="仓库" width="110" align="center">
          <template #default="{ row }">{{ catalog.warehouseLabel(row.warehouseId) }}</template>
        </el-table-column>
        <el-table-column prop="supplierId" label="供应商" width="100" align="center">
          <template #default="{ row }">{{ row.supplierId ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="应收合计" width="140" align="right">
          <template #default="{ row }">
            <span class="wms-num">{{ row.totalExpectedQty.toFixed(4) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="明细行" width="90" align="center">
          <template #default="{ row }">{{ row.lines.length }}</template>
        </el-table-column>
        <el-table-column label="状态" width="110" align="center">
          <template #default="{ row }">
            <el-tag :type="RECEIPT_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ RECEIPT_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="到货时间" width="190">
          <template #default="{ row }">{{ row.actualArrivalAt?.replace('T', ' ').slice(0, 19) ?? '—' }}</template>
        </el-table-column>
        <el-table-column label="操作" width="100" fixed="right" align="center">
          <template #default="{ row }">
            <el-button link type="primary" @click="openDetail(row)">打开</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有收货单，点右上角「新建收货单」开始</div>
        </template>
      </el-table>
    </div>

    <el-dialog v-model="createVisible" title="新建收货单" width="720px">
      <el-form label-width="106px">
        <el-form-item label="收货单号">
          <el-input v-model="form.receiptNo" />
        </el-form-item>

        <el-form-item label="来源类型">
          <el-radio-group v-model="form.sourceType" @change="onSourceTypeChange">
            <el-radio v-for="(label, code) in SOURCE_TYPE_LABEL" :key="code" :value="Number(code)">
              {{ label }}
            </el-radio>
          </el-radio-group>
        </el-form-item>

        <el-form-item label="收货仓库">
          <el-select v-model="form.warehouseId" placeholder="选择仓库" style="width: 240px">
            <el-option
              v-for="wh in physicalWarehouses"
              :key="wh.id"
              :label="`${wh.warehouseCode}（Id ${wh.id}）`"
              :value="wh.id"
            />
          </el-select>
        </el-form-item>

        <el-form-item label="供应商" :required="supplierRequired">
          <el-select
            v-model="form.supplierId"
            placeholder="采购收货必填"
            clearable
            :disabled="!supplierRequired"
            style="width: 260px"
          >
            <el-option
              v-for="partner in partners"
              :key="partner.id"
              :label="`${partner.partnerCode} ${partner.partnerName}`"
              :value="partner.id"
            />
          </el-select>
        </el-form-item>

        <el-form-item label="预计到货">
          <el-date-picker
            v-model="form.expectedArrivalDate"
            type="date"
            value-format="YYYY-MM-DD"
            placeholder="可不填"
          />
        </el-form-item>

        <el-form-item label="明细">
          <div class="wms-lines-editor">
            <div v-for="(line, index) in form.lines" :key="index" class="wms-line">
              <el-select
                v-model="line.materialId"
                placeholder="选择物料"
                style="width: 260px"
                @change="(value: number) => onMaterialChange(index, value)"
              >
                <el-option
                  v-for="material in materials"
                  :key="material.id"
                  :label="`${material.materialCode} ${material.materialName}`"
                  :value="material.id"
                />
              </el-select>

              <span class="wms-unit">{{ line.unitCode || '—' }}</span>

              <el-input-number v-model="line.expectedQuantity" :min="0.0001" :precision="4" :step="1" />

              <el-button link type="danger" @click="removeLine(index)">删除</el-button>
            </div>

            <el-button link type="primary" @click="addLine">+ 添加一行</el-button>
          </div>
        </el-form-item>

        <div class="wms-tip">建单只登记应收数量；点收时才真正写入库存，拒收的数量不会进库存</div>
      </el-form>

      <template #footer>
        <el-button @click="createVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitCreate">创建</el-button>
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

.wms-lines-editor {
  width: 100%;
}

.wms-line {
  display: flex;
  align-items: center;
  gap: var(--wms-space-2);
  margin-bottom: var(--wms-space-2);
}

.wms-unit {
  width: 48px;
  color: var(--wms-text-regular);
  text-align: center;
}

.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  padding-left: 106px;
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
