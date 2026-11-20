<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { listMaterials, createMaterial, updateMaterial } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import type { MaterialListItem } from '@/api/types';

const rows = ref<MaterialListItem[]>([]);
const loading = ref(false);
const keyword = ref('');
const activeFilter = ref<'' | 'true' | 'false'>('');

const page = ref(1);
const pageSize = ref(20);
const total = computed(() => rows.value.length);
const pagedRows = computed(() => {
  const start = (page.value - 1) * pageSize.value;
  return rows.value.slice(start, start + pageSize.value);
});

const dialogVisible = ref(false);
const submitting = ref(false);
const editingId = ref<number | null>(null);
const fieldErrors = ref<Record<string, string[]>>({});

const form = reactive({
  materialCode: '',
  materialName: '',
  baseUnitCode: 'KG',
  isBatchManaged: false,
  isShelfLifeManaged: false,
  isInspectionExempt: false,
  safetyStock: 0,
  specification: '',
  remark: ''
});

const isEdit = computed(() => editingId.value !== null);
const title = computed(() => (isEdit.value ? '编辑物料' : '新建物料'));

async function load(): Promise<void> {
  loading.value = true;
  try {
    const isActive = activeFilter.value === '' ? undefined : activeFilter.value === 'true';
    rows.value = await listMaterials(keyword.value || undefined, isActive);
    page.value = 1;
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载物料失败'));
  } finally {
    loading.value = false;
  }
}

function openCreate(): void {
  editingId.value = null;
  form.materialCode = '';
  form.materialName = '';
  form.baseUnitCode = 'KG';
  form.isBatchManaged = false;
  form.isShelfLifeManaged = false;
  form.isInspectionExempt = false;
  form.safetyStock = 0;
  form.specification = '';
  form.remark = '';
  fieldErrors.value = {};
  dialogVisible.value = true;
}

function openEdit(row: MaterialListItem): void {
  editingId.value = row.id;
  form.materialCode = row.materialCode;
  form.materialName = row.materialName;
  form.baseUnitCode = row.baseUnitCode;
  form.isBatchManaged = row.isBatchManaged;
  form.isShelfLifeManaged = row.isShelfLifeManaged;
  form.isInspectionExempt = row.isInspectionExempt;
  form.safetyStock = 0;
  form.specification = '';
  form.remark = '';
  fieldErrors.value = {};
  dialogVisible.value = true;
}

async function submit(): Promise<void> {
  fieldErrors.value = {};

  if (!form.materialName.trim()) {
    ElMessage.warning('物料名称不能为空');
    return;
  }

  if (!isEdit.value && !form.materialCode.trim()) {
    ElMessage.warning('物料编码不能为空');
    return;
  }

  submitting.value = true;
  try {
    if (isEdit.value) {
      await updateMaterial(editingId.value!, {
        materialName: form.materialName,
        isInspectionExempt: form.isInspectionExempt,
        safetyStock: form.safetyStock,
        specification: form.specification || null,
        remark: form.remark || null
      });
      ElMessage.success('已保存');
    } else {
      await createMaterial({
        materialCode: form.materialCode,
        materialName: form.materialName,
        baseUnitCode: form.baseUnitCode,
        isBatchManaged: form.isBatchManaged,
        isShelfLifeManaged: form.isShelfLifeManaged,
        isInspectionExempt: form.isInspectionExempt,
        safetyStock: form.safetyStock,
        specification: form.specification || null,
        remark: form.remark || null
      });
      ElMessage.success('物料已创建');
    }

    dialogVisible.value = false;
    await load();
  } catch (error) {
    fieldErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '保存失败'));
  } finally {
    submitting.value = false;
  }
}

function reset(): void {
  keyword.value = '';
  activeFilter.value = '';
  void load();
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">物料主数据</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ total }} 条</span>
        <el-button type="primary" @click="openCreate">新建物料</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-input v-model="keyword" placeholder="物料编码或名称" clearable style="width: 240px" @keyup.enter="load" />
        <el-select v-model="activeFilter" placeholder="启用状态" clearable style="width: 140px">
          <el-option label="启用" value="true" />
          <el-option label="停用" value="false" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
        <el-button @click="reset">重置</el-button>
      </div>

      <el-table v-loading="loading" :data="pagedRows" class="wms-table" border>
        <el-table-column prop="materialCode" label="编码" width="140" />
        <el-table-column prop="materialName" label="名称" min-width="200" show-overflow-tooltip />
        <el-table-column prop="baseUnitCode" label="单位" width="90" align="center" />
        <el-table-column label="批次" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isBatchManaged ? 'success' : 'info'" size="small" effect="plain">
              {{ row.isBatchManaged ? '管批次' : '不管' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="效期" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isShelfLifeManaged ? 'warning' : 'info'" size="small" effect="plain">
              {{ row.isShelfLifeManaged ? '管效期' : '不管' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="免检" width="80" align="center">
          <template #default="{ row }">{{ row.isInspectionExempt ? '是' : '否' }}</template>
        </el-table-column>
        <el-table-column label="状态" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
              {{ row.isActive ? '启用' : '停用' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="90" fixed="right" align="center">
          <template #default="{ row }">
            <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">没有符合条件的物料，试试清空筛选条件</div>
        </template>
      </el-table>

      <div class="wms-pagination">
        <el-pagination
          v-model:current-page="page"
          v-model:page-size="pageSize"
          :total="total"
          :page-sizes="[20, 50, 100]"
          layout="total, sizes, prev, pager, next"
        />
      </div>
    </div>

    <el-dialog v-model="dialogVisible" :title="title" width="520px">
      <el-form label-width="96px">
        <el-form-item label="物料编码" :required="!isEdit">
          <el-input v-model="form.materialCode" :disabled="isEdit" placeholder="如 MAT-005" />
        </el-form-item>
        <div v-for="msg in fieldErrors.materialCode ?? fieldErrors.MaterialCode ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="物料名称">
          <el-input v-model="form.materialName" placeholder="如 冷轧钢板" />
        </el-form-item>
        <div v-for="msg in fieldErrors.materialName ?? fieldErrors.MaterialName ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="基本单位" :required="!isEdit">
          <el-input v-model="form.baseUnitCode" :disabled="isEdit" placeholder="如 KG / PCS" />
        </el-form-item>
        <div class="wms-tip">单位创建后不可改：已有库存按原单位记账，改了会让换算全部失真</div>

        <el-form-item label="安全库存">
          <el-input-number v-model="form.safetyStock" :min="0" :precision="4" :step="1" />
        </el-form-item>

        <el-form-item label="管批次">
          <el-switch v-model="form.isBatchManaged" :disabled="isEdit" />
        </el-form-item>
        <el-form-item label="管效期">
          <el-switch v-model="form.isShelfLifeManaged" :disabled="isEdit" />
        </el-form-item>
        <el-form-item label="免检">
          <el-switch v-model="form.isInspectionExempt" />
        </el-form-item>

        <el-form-item label="规格">
          <el-input v-model="form.specification" placeholder="可不填" />
        </el-form-item>
        <el-form-item label="备注">
          <el-input v-model="form.remark" type="textarea" :rows="2" placeholder="可不填" />
        </el-form-item>
      </el-form>

      <template #footer>
        <el-button @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submit">保存</el-button>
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

.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  padding-left: 96px;
  margin-bottom: var(--wms-space-2);
}

.wms-field-error {
  color: var(--wms-danger);
  font-size: 12px;
  padding-left: 96px;
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
