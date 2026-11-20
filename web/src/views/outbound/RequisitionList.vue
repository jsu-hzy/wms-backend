<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import {
  listRequisitions,
  createRequisition,
  shipRequisition,
  releaseRequisition,
  REQUISITION_STATUS_LABEL,
  REQUISITION_STATUS_TAG,
  PRIORITY_LABEL,
  type RequisitionDto
} from '@/api/outbound';
import { listMaterials, listWarehouses, type MaterialListItem } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';

const catalog = useCatalogStore();

const rows = ref<RequisitionDto[]>([]);
const materials = ref<MaterialListItem[]>([]);
const warehouses = ref<{ id: number; warehouseCode: string; isVirtual: boolean }[]>([]);
const loading = ref(false);
const statusFilter = ref<number | ''>('');
const busyId = ref<number | null>(null);

const createVisible = ref(false);
const submitting = ref(false);
const fieldErrors = ref<Record<string, string[]>>({});

/** 单号默认给一个可读的临时值；真实项目应由后端单号规则生成 */
function defaultNo(): string {
  const now = new Date();
  const pad = (value: number) => String(value).padStart(2, '0');
  return `REQ-${String(now.getFullYear()).slice(2)}${pad(now.getMonth() + 1)}${pad(now.getDate())}${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
}

const form = reactive({
  requisitionNo: defaultNo(),
  warehouseId: 1 as number | undefined,
  requesterDept: '',
  priority: 2,
  lines: [{ materialId: undefined as number | undefined, unitCode: '', requestedQuantity: 1 }]
});

const physicalWarehouses = computed(() => warehouses.value.filter((w) => !w.isVirtual));

async function load(): Promise<void> {
  loading.value = true;
  try {
    const status = statusFilter.value === '' ? undefined : statusFilter.value;
    rows.value = await listRequisitions(status);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载要料单失败'));
  } finally {
    loading.value = false;
  }
}

async function loadLookups(): Promise<void> {
  try {
    const [materialList, warehouseList] = await Promise.all([listMaterials(), listWarehouses()]);
    materials.value = materialList;
    warehouses.value = warehouseList;
  } catch {
    // 主数据加载失败不阻断列表展示，只影响建单弹窗的下拉
  }
}

function openCreate(): void {
  form.requisitionNo = defaultNo();
  form.warehouseId = physicalWarehouses.value[0]?.id ?? 1;
  form.requesterDept = '';
  form.priority = 2;
  form.lines = [{ materialId: undefined, unitCode: '', requestedQuantity: 1 }];
  fieldErrors.value = {};
  createVisible.value = true;
}

function addLine(): void {
  form.lines.push({ materialId: undefined, unitCode: '', requestedQuantity: 1 });
}

function removeLine(index: number): void {
  if (form.lines.length === 1) {
    ElMessage.warning('至少要有一行明细');
    return;
  }
  form.lines.splice(index, 1);
}

/** 选中物料后自动带出单位：让用户手填单位是多余的错误来源 */
function onMaterialChange(index: number, materialId: number): void {
  const material = materials.value.find((item) => item.id === materialId);
  form.lines[index].unitCode = material?.baseUnitCode ?? '';
}

async function submitCreate(): Promise<void> {
  fieldErrors.value = {};

  const invalid = form.lines.some((line) => !line.materialId || line.requestedQuantity <= 0);
  if (invalid) {
    ElMessage.warning('每行都要选择物料且数量大于 0');
    return;
  }

  if (!form.warehouseId) {
    ElMessage.warning('请选择发货仓库');
    return;
  }

  submitting.value = true;
  try {
    await createRequisition({
      requisitionNo: form.requisitionNo,
      warehouseId: form.warehouseId,
      requesterDept: form.requesterDept || undefined,
      priority: form.priority,
      lines: form.lines.map((line) => ({
        materialId: line.materialId!,
        unitCode: line.unitCode,
        requestedQuantity: line.requestedQuantity
      }))
    });

    createVisible.value = false;
    ElMessage.success('建单成功，库存已分配');
    await load();
  } catch (error) {
    // 分配不到库存会以 422 返回，提示文案直接来自后端（含"还差多少"）
    fieldErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '建单失败'));
  } finally {
    submitting.value = false;
  }
}

async function doShip(row: RequisitionDto): Promise<void> {
  try {
    await ElMessageBox.confirm('发货后货会转入在途仓，确认？', '发货', {
      type: 'warning',
      confirmButtonText: '确认发货',
      cancelButtonText: '取消'
    });
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await shipRequisition(row.id);
    ElMessage.success('已发货，货在在途仓');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '发货失败'));
  } finally {
    busyId.value = null;
  }
}

async function doRelease(row: RequisitionDto): Promise<void> {
  try {
    await ElMessageBox.confirm('释放后占用的库存会退回可用，单据回到「新建」。确认？', '释放占用', {
      type: 'warning',
      confirmButtonText: '确认释放',
      cancelButtonText: '取消'
    });
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await releaseRequisition(row.id);
    ElMessage.success('已释放占用');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '释放失败'));
  } finally {
    busyId.value = null;
  }
}

onMounted(async () => {
  await Promise.all([load(), loadLookups(), catalog.ensureLoaded()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">要料单</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ rows.length }} 张</span>
        <el-button type="primary" @click="openCreate">新建要料单</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="statusFilter" placeholder="单据状态" clearable style="width: 160px">
          <el-option
            v-for="(label, code) in REQUISITION_STATUS_LABEL"
            :key="code"
            :label="label"
            :value="Number(code)"
          />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
      </div>

      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="requisitionNo" label="要料单号" width="200" />
        <el-table-column label="仓库" width="110" align="center">
          <template #default="{ row }">{{ catalog.warehouseLabel(row.warehouseId) }}</template>
        </el-table-column>
        <el-table-column label="优先级" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.priority === 1 ? 'danger' : 'info'" size="small" effect="plain">
              {{ PRIORITY_LABEL[row.priority] ?? row.priority }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="申请合计" width="140" align="right">
          <template #default="{ row }">
            <span class="wms-num">{{ row.totalRequestedQuantity.toFixed(4) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="明细行" width="90" align="center">
          <template #default="{ row }">{{ row.lines.length }}</template>
        </el-table-column>
        <el-table-column label="状态" width="110" align="center">
          <template #default="{ row }">
            <el-tag :type="REQUISITION_STATUS_TAG[row.status] ?? 'info'" size="small">
              {{ REQUISITION_STATUS_LABEL[row.status] ?? row.status }}
            </el-tag>
          </template>
        </el-table-column>

        <el-table-column label="操作" width="170" align="center" fixed="right">
          <template #default="{ row }">
            <el-button
              v-if="row.status === 2"
              link
              type="primary"
              :loading="busyId === row.id"
              @click="doRelease(row)"
            >释放</el-button>
            <el-button
              v-if="row.status === 2 || row.status === 4"
              link
              type="success"
              :loading="busyId === row.id"
              @click="doShip(row)"
            >发货</el-button>
            <span v-if="row.status !== 2 && row.status !== 4" class="wms-done">—</span>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有要料单，点右上角「新建要料单」开始</div>
        </template>
      </el-table>
    </div>

    <el-dialog v-model="createVisible" title="新建要料单" width="720px">
      <el-form label-width="96px">
        <el-form-item label="要料单号">
          <el-input v-model="form.requisitionNo" />
        </el-form-item>

        <el-form-item label="发货仓库">
          <el-select v-model="form.warehouseId" placeholder="选择仓库" style="width: 240px">
            <el-option
              v-for="wh in physicalWarehouses"
              :key="wh.id"
              :label="`${wh.warehouseCode}（Id ${wh.id}）`"
              :value="wh.id"
            />
          </el-select>
        </el-form-item>

        <el-form-item label="需求部门">
          <el-input v-model="form.requesterDept" placeholder="如：装配一车间" style="width: 240px" />
        </el-form-item>

        <el-form-item label="优先级">
          <el-radio-group v-model="form.priority">
            <el-radio :value="1">紧急</el-radio>
            <el-radio :value="2">普通</el-radio>
            <el-radio :value="3">低</el-radio>
          </el-radio-group>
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

              <el-input-number v-model="line.requestedQuantity" :min="0.0001" :precision="4" :step="1" />

              <el-button link type="danger" @click="removeLine(index)">删除</el-button>
            </div>

            <el-button link type="primary" @click="addLine">+ 添加一行</el-button>
          </div>
        </el-form-item>

        <div class="wms-tip">
          提交时会立即分配库存：任一行分不到就整单失败，不会留下"部分分配"的单据
        </div>
      </el-form>

      <template #footer>
        <el-button @click="createVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitCreate">提交并分配</el-button>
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
  padding-left: 96px;
}

.wms-done {
  color: var(--wms-text-muted);
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
