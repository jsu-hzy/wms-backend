<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import {
  listEmployees,
  createEmployee,
  updateEmployee,
  setEmployeeActive,
  setEmployeeZones,
  listWarehouses,
  listZones
} from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import type { EmployeeDto, WarehouseDto, ZoneDto } from '@/api/types';

const rows = ref<EmployeeDto[]>([]);
const warehouses = ref<WarehouseDto[]>([]);
const zones = ref<ZoneDto[]>([]);
const loading = ref(false);
const busyId = ref<number | null>(null);

/** 在途虚拟仓不参与货位管理，它的库区也不该被绑定成"可作业库区" */
const physicalWarehouses = computed(() => warehouses.value.filter((item) => !item.isVirtual));

const zoneById = computed(() => new Map(zones.value.map((item) => [item.id, item])));
const warehouseById = computed(() => new Map(warehouses.value.map((item) => [item.id, item])));

/** 按仓库分组展示库区：一串平铺的库区编码在几十个库区时根本认不出属于哪个仓 */
const zoneGroups = computed(() =>
  physicalWarehouses.value
    .map((warehouse) => ({
      warehouse,
      zones: zones.value.filter((zone) => zone.warehouseId === warehouse.id && zone.isActive)
    }))
    .filter((group) => group.zones.length > 0)
);

function zoneLabel(zoneId: number): string {
  const zone = zoneById.value.get(zoneId);
  if (!zone) {
    return `#${zoneId}`;
  }

  const warehouse = warehouseById.value.get(zone.warehouseId);
  return warehouse ? `${warehouse.warehouseCode}/${zone.zoneCode}` : zone.zoneCode;
}

async function load(): Promise<void> {
  loading.value = true;
  try {
    rows.value = await listEmployees();
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载员工失败'));
  } finally {
    loading.value = false;
  }
}

async function loadLookups(): Promise<void> {
  try {
    const [warehouseList, zoneList] = await Promise.all([listWarehouses(), listZones()]);
    warehouses.value = warehouseList;
    zones.value = zoneList;
  } catch {
    // 主数据加载失败只影响库区绑定弹窗
  }
}

// ── 基本信息弹窗 ──────────────────────────────────────

const dialogVisible = ref(false);
const submitting = ref(false);
const editingId = ref<number | null>(null);
const fieldErrors = ref<Record<string, string[]>>({});

const form = reactive({ employeeNo: '', employeeName: '' });

const isEdit = computed(() => editingId.value !== null);
const title = computed(() => (isEdit.value ? '编辑员工' : '新建员工'));

function openCreate(): void {
  editingId.value = null;
  form.employeeNo = '';
  form.employeeName = '';
  fieldErrors.value = {};
  dialogVisible.value = true;
}

function openEdit(row: EmployeeDto): void {
  editingId.value = row.id;
  form.employeeNo = row.employeeNo;
  form.employeeName = row.employeeName;
  fieldErrors.value = {};
  dialogVisible.value = true;
}

async function submit(): Promise<void> {
  fieldErrors.value = {};

  if (!form.employeeName.trim()) {
    ElMessage.warning('姓名不能为空');
    return;
  }

  if (!isEdit.value && !form.employeeNo.trim()) {
    ElMessage.warning('工号不能为空');
    return;
  }

  submitting.value = true;
  try {
    if (isEdit.value) {
      // UpdateEmployeeRequest 只有姓名：工号是登录凭据的关联字段，不允许改
      await updateEmployee(editingId.value!, { employeeName: form.employeeName });
      ElMessage.success('已保存');
    } else {
      await createEmployee({ employeeNo: form.employeeNo, employeeName: form.employeeName });
      ElMessage.success('员工已创建');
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

// ── 可作业库区弹窗 ────────────────────────────────────

const zoneDialogVisible = ref(false);
const zoneSubmitting = ref(false);
const zoneTarget = ref<EmployeeDto | null>(null);
const selectedZoneIds = ref<number[]>([]);

function openZones(row: EmployeeDto): void {
  zoneTarget.value = row;
  // 复制而不是引用：勾选过程中不该改动列表里的数据
  selectedZoneIds.value = [...row.zoneIds];
  zoneDialogVisible.value = true;
}

async function submitZones(): Promise<void> {
  if (!zoneTarget.value) {
    return;
  }

  zoneSubmitting.value = true;
  try {
    // 整体替换语义：这里传的就是"最终勾选结果"，包括空数组（表示收回全部权限）
    await setEmployeeZones(zoneTarget.value.id, selectedZoneIds.value);
    ElMessage.success(
      selectedZoneIds.value.length === 0 ? '已收回全部库区权限' : '可作业库区已保存'
    );
    zoneDialogVisible.value = false;
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '保存库区失败'));
  } finally {
    zoneSubmitting.value = false;
  }
}

// ── 停用 / 启用 ───────────────────────────────────────

async function toggleActive(row: EmployeeDto): Promise<void> {
  const next = !row.isActive;

  try {
    await ElMessageBox.confirm(
      next
        ? `确认启用员工「${row.employeeName}」？`
        : `停用后该员工不能再领取拣货任务。确认停用「${row.employeeName}」？`,
      next ? '启用员工' : '停用员工',
      { type: 'warning', confirmButtonText: next ? '确认启用' : '确认停用', cancelButtonText: '取消' }
    );
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await setEmployeeActive(row.id, next);
    ElMessage.success(next ? '已启用' : '已停用');
    await load();
  } catch (error) {
    ElMessage.error(extractMessage(error, '操作失败'));
  } finally {
    busyId.value = null;
  }
}

onMounted(async () => {
  await Promise.all([load(), loadLookups()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">员工</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ rows.length }} 人</span>
        <el-button type="primary" @click="openCreate">新建员工</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="employeeNo" label="工号" width="160" />
        <el-table-column prop="employeeName" label="姓名" width="160" />
        <el-table-column label="可作业库区" min-width="280">
          <template #default="{ row }">
            <template v-if="row.zoneIds.length > 0">
              <el-tag v-for="zoneId in row.zoneIds" :key="zoneId" size="small" effect="plain" class="wms-zone-tag">
                {{ zoneLabel(zoneId) }}
              </el-tag>
            </template>
            <!-- 没有库区意味着该员工领取不到任何拣货任务，必须显式提示而不是留空 -->
            <span v-else class="wms-none">未绑定（领不到拣货任务）</span>
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
              {{ row.isActive ? '启用' : '停用' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="200" align="center" fixed="right">
          <template #default="{ row }">
            <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
            <el-button link type="primary" @click="openZones(row)">可作业库区</el-button>
            <el-button
              link
              :type="row.isActive ? 'danger' : 'success'"
              :loading="busyId === row.id"
              @click="toggleActive(row)"
            >{{ row.isActive ? '停用' : '启用' }}</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <div class="wms-empty">还没有维护员工</div>
        </template>
      </el-table>

      <div class="wms-tip">
        主数据只停用不删除：历史拣货任务与库存流水都引用着操作人，硬删会让这些记录查不出是谁做的。
      </div>
    </div>

    <!-- 基本信息 -->
    <el-dialog v-model="dialogVisible" :title="title" width="480px">
      <el-form label-width="88px">
        <el-form-item label="工号" :required="!isEdit">
          <el-input v-model="form.employeeNo" :disabled="isEdit" placeholder="如 E0001，最多 32 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.employeeNo ?? fieldErrors.EmployeeNo ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="姓名">
          <el-input v-model="form.employeeName" placeholder="如 张三，最多 50 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.employeeName ?? fieldErrors.EmployeeName ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <div v-if="isEdit" class="wms-tip wms-tip--form">
          工号不可改：它是与登录凭据关联的字段，改工号会让历史经手记录对不上人。
        </div>
      </el-form>

      <template #footer>
        <el-button @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submit">保存</el-button>
      </template>
    </el-dialog>

    <!-- 可作业库区 -->
    <el-dialog v-model="zoneDialogVisible" title="可作业库区" width="560px">
      <p class="wms-dialog-hint">
        决定该员工在 PDA 上能看到哪些库区的拣货任务。保存为整体替换：不勾就代表收回权限。
      </p>

      <el-checkbox-group v-model="selectedZoneIds" class="wms-zone-groups">
        <div v-for="group in zoneGroups" :key="group.warehouse.id" class="wms-zone-group">
          <div class="wms-zone-group__title">{{ group.warehouse.warehouseCode }} {{ group.warehouse.warehouseName }}</div>
          <div class="wms-zone-group__items">
            <el-checkbox v-for="zone in group.zones" :key="zone.id" :value="zone.id">
              {{ zone.zoneCode }}（{{ zone.zoneName }}）
            </el-checkbox>
          </div>
        </div>
      </el-checkbox-group>

      <div v-if="zoneGroups.length === 0" class="wms-none">没有可绑定的库区（实体仓下还没有启用库区）</div>

      <template #footer>
        <el-button @click="zoneDialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="zoneSubmitting" @click="submitZones">保存</el-button>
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

.wms-zone-tag {
  margin-right: var(--wms-space-1);
  margin-bottom: var(--wms-space-1);
}

.wms-none {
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
  margin-bottom: var(--wms-space-2);
}

.wms-dialog-hint {
  margin: 0 0 var(--wms-space-3);
  color: var(--wms-text-regular);
  font-size: 12px;
}

.wms-zone-groups {
  display: block;
  max-height: 320px;
  overflow-y: auto;
}

.wms-zone-group {
  margin-bottom: var(--wms-space-3);
}

.wms-zone-group__title {
  font-weight: 600;
  margin-bottom: var(--wms-space-1);
}

.wms-zone-group__items {
  display: flex;
  flex-wrap: wrap;
  gap: var(--wms-space-2);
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
