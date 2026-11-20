<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import { listWarehouses, createWarehouse, updateWarehouse, setWarehouseActive } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import type { WarehouseDto } from '@/api/types';

const rows = ref<WarehouseDto[]>([]);
const loading = ref(false);
const busyId = ref<number | null>(null);

const dialogVisible = ref(false);
const submitting = ref(false);
const editingId = ref<number | null>(null);
const fieldErrors = ref<Record<string, string[]>>({});

const form = reactive({
  warehouseCode: '',
  warehouseName: ''
});

const isEdit = computed(() => editingId.value !== null);
const title = computed(() => (isEdit.value ? '编辑仓库' : '新建仓库'));

async function load(): Promise<void> {
  loading.value = true;
  try {
    rows.value = await listWarehouses();
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载仓库失败'));
  } finally {
    loading.value = false;
  }
}

function openCreate(): void {
  editingId.value = null;
  form.warehouseCode = '';
  form.warehouseName = '';
  fieldErrors.value = {};
  dialogVisible.value = true;
}

function openEdit(row: WarehouseDto): void {
  editingId.value = row.id;
  form.warehouseCode = row.warehouseCode;
  form.warehouseName = row.warehouseName;
  fieldErrors.value = {};
  dialogVisible.value = true;
}

async function submit(): Promise<void> {
  fieldErrors.value = {};

  if (!form.warehouseName.trim()) {
    ElMessage.warning('仓库名称不能为空');
    return;
  }

  if (!isEdit.value && !form.warehouseCode.trim()) {
    ElMessage.warning('仓库编码不能为空');
    return;
  }

  submitting.value = true;
  try {
    if (isEdit.value) {
      await updateWarehouse(editingId.value!, { warehouseName: form.warehouseName });
      ElMessage.success('已保存');
    } else {
      await createWarehouse({
        warehouseCode: form.warehouseCode,
        warehouseName: form.warehouseName,
        // 固定 false：在途仓不是真仓库，不参与货位管理，报表也要排除它。
        // 让用户随手勾出第二个"在途仓"，总库存就会被算两遍，且很难发现。
        // 在途仓由系统初始化时配置一次，不在日常维护界面里开放。
        isVirtual: false
      });
      ElMessage.success('仓库已创建');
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

async function toggleActive(row: WarehouseDto): Promise<void> {
  const nextActive = !row.isActive;

  try {
    await ElMessageBox.confirm(
      nextActive
        ? `确认启用仓库「${row.warehouseCode}」？`
        : `停用后该仓库不能再被收货/要料单选用（下面的启用库区会导致停用被拒绝）。确认停用「${row.warehouseCode}」？`,
      nextActive ? '启用仓库' : '停用仓库',
      { type: 'warning', confirmButtonText: nextActive ? '确认启用' : '确认停用', cancelButtonText: '取消' }
    );
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await setWarehouseActive(row.id, nextActive);
    ElMessage.success(nextActive ? '已启用' : '已停用');
    await load();
  } catch (error) {
    // 库里还有启用的库区时后端会拒绝，提示直接用它给的文案
    ElMessage.error(extractMessage(error, '操作失败'));
  } finally {
    busyId.value = null;
  }
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">仓库与库区</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ rows.length }} 个仓库</span>
        <el-button type="primary" @click="openCreate">新建仓库</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="warehouseCode" label="编码" width="160" />
        <el-table-column prop="warehouseName" label="名称" min-width="220" />
        <el-table-column label="类型" width="160" align="center">
          <template #default="{ row }">
            <!-- 在途虚拟仓必须显式标出来：报表统计要排除它，否则会虚增在库量 -->
            <el-tag :type="row.isVirtual ? 'warning' : 'info'" size="small" effect="plain">
              {{ row.isVirtual ? '在途虚拟仓' : '实体仓' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
              {{ row.isActive ? '启用' : '停用' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="150" align="center" fixed="right">
          <template #default="{ row }">
            <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
            <el-button
              link
              :type="row.isActive ? 'danger' : 'success'"
              :loading="busyId === row.id"
              @click="toggleActive(row)"
            >{{ row.isActive ? '停用' : '启用' }}</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有维护仓库</div>
        </template>
      </el-table>

      <div class="wms-tip">
        主数据只停用不删除：历史单据引用着这些仓库，硬删会让旧单据查不出仓库名。
        在途仓由系统预置，不在此处新建。
      </div>
    </div>

    <el-dialog v-model="dialogVisible" :title="title" width="480px">
      <el-form label-width="88px">
        <el-form-item label="仓库编码" :required="!isEdit">
          <el-input v-model="form.warehouseCode" :disabled="isEdit" placeholder="如 WH-02，最多 16 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.warehouseCode ?? fieldErrors.WarehouseCode ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="仓库名称">
          <el-input v-model="form.warehouseName" placeholder="如 二号成品仓，最多 64 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.warehouseName ?? fieldErrors.WarehouseName ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <div class="wms-tip wms-tip--form">
          这里创建的始终是实体仓。在途仓不参与货位管理、报表必须排除，
          勾错会让总库存把在途算两遍，所以不开放此选项。
        </div>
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
  margin-top: var(--wms-space-2);
}

.wms-tip--form {
  padding-left: 88px;
}

.wms-field-error {
  color: var(--wms-danger);
  font-size: 12px;
  padding-left: 88px;
}

.wms-empty {
  color: var(--wms-text-muted);
  padding: var(--wms-space-6) 0;
}
</style>
