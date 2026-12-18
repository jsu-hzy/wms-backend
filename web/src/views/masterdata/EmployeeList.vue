<script setup lang="ts">
import { computed, onMounted, reactive } from 'vue';
import DataTable from '@/components/DataTable.vue';
import FormDialog from '@/components/FormDialog.vue';
import type { FormField } from '@/components/FormDialog.vue';
import { CrudPage } from '@/core/crudPage';
import type { Column } from '@/core/table';
import { employeeApi, warehouseApi, zoneApi } from '@/api/masterData';
import { extractMessage } from '@/api/http';
import { ElMessage } from 'element-plus';
import type { EmployeeDto, WarehouseDto, ZoneDto } from '@/api/types';

interface EmployeeForm {
  employeeNo: string;
  employeeName: string;
}

class EmployeePage extends CrudPage<EmployeeDto, EmployeeForm, { employeeNo: string; employeeName: string }, { employeeName: string }> {
  protected readonly entityName = '员工';
  protected readonly api = employeeApi;

  warehouses: WarehouseDto[] = [];
  zones: ZoneDto[] = [];

  /** 可作业库区弹窗（整体替换语义，与基本信息弹窗分开）。 */
  zoneDialogVisible = false;
  zoneSubmitting = false;
  zoneTarget: EmployeeDto | null = null;
  selectedZoneIds: number[] = [];

  protected get createdMessage(): string {
    return '员工已创建';
  }

  protected stopHint(row: EmployeeDto): string {
    return `停用后该员工不能再领取拣货任务。确认停用「${row.employeeName}」？`;
  }

  protected emptyForm(): EmployeeForm {
    return { employeeNo: '', employeeName: '' };
  }

  protected fromRow(row: EmployeeDto): Partial<EmployeeForm> {
    return { employeeNo: row.employeeNo, employeeName: row.employeeName };
  }

  protected validate(form: EmployeeForm): string | null {
    if (!form.employeeName.trim()) return '姓名不能为空';
    if (!this.isEdit && !form.employeeNo.trim()) return '工号不能为空';
    return null;
  }

  protected toCreate(form: EmployeeForm): { employeeNo: string; employeeName: string } {
    return { employeeNo: form.employeeNo, employeeName: form.employeeName };
  }

  protected toUpdate(form: EmployeeForm): { employeeName: string } {
    // UpdateEmployeeRequest 只有姓名：工号是登录凭据的关联字段，不允许改
    return { employeeName: form.employeeName };
  }

  /** 在途虚拟仓不参与货位管理，它的库区也不该被绑定成「可作业库区」。 */
  get physicalWarehouses(): WarehouseDto[] {
    return this.warehouses.filter((item) => !item.isVirtual);
  }

  /** 按仓库分组展示库区：一串平铺的库区编码在几十个库区时根本认不出属于哪个仓。 */
  get zoneGroups(): { warehouse: WarehouseDto; zones: ZoneDto[] }[] {
    return this.physicalWarehouses
      .map((warehouse) => ({
        warehouse,
        zones: this.zones.filter((zone) => zone.warehouseId === warehouse.id && zone.isActive)
      }))
      .filter((group) => group.zones.length > 0);
  }

  zoneLabel(zoneId: number): string {
    const zone = this.zones.find((item) => item.id === zoneId);
    if (!zone) return `#${zoneId}`;
    const warehouse = this.warehouses.find((item) => item.id === zone.warehouseId);
    return warehouse ? `${warehouse.warehouseCode}/${zone.zoneCode}` : zone.zoneCode;
  }

  async loadLookups(): Promise<void> {
    try {
      [this.warehouses, this.zones] = await Promise.all([warehouseApi.list(), zoneApi.list()]);
    } catch {
      // 主数据加载失败只影响库区绑定弹窗，不打断员工列表
    }
  }

  openZones(row: EmployeeDto): void {
    this.zoneTarget = row;
    // 复制而不是引用：勾选过程中不该改动列表里的数据
    this.selectedZoneIds = [...row.zoneIds];
    this.zoneDialogVisible = true;
  }

  async submitZones(): Promise<void> {
    if (!this.zoneTarget) return;

    this.zoneSubmitting = true;
    try {
      // 整体替换语义：这里传的就是「最终勾选结果」，包括空数组（表示收回全部权限）
      await employeeApi.setZones(this.zoneTarget.id, this.selectedZoneIds);
      ElMessage.success(this.selectedZoneIds.length === 0 ? '已收回全部库区权限' : '可作业库区已保存');
      this.zoneDialogVisible = false;
      await this.load();
    } catch (error) {
      ElMessage.error(extractMessage(error, '保存库区失败'));
    } finally {
      this.zoneSubmitting = false;
    }
  }
}

const vm = reactive(new EmployeePage());

const columns: Column<EmployeeDto>[] = [
  { key: 'no', label: '工号', prop: 'employeeNo', width: 160 },
  { key: 'name', label: '姓名', prop: 'employeeName', width: 160 },
  { key: 'zones', label: '可作业库区', minWidth: 280, slot: 'zones' },
  {
    key: 'active',
    label: '状态',
    width: 100,
    align: 'center',
    tag: (row) => ({ text: row.isActive ? '启用' : '停用', type: row.isActive ? 'success' : 'info' })
  },
  { key: 'actions', label: '操作', width: 220, align: 'center', fixed: 'right', slot: 'actions' }
];

const fields: FormField[] = [
  { key: 'employeeNo', label: '工号', placeholder: '如 E0001，最多 32 字', required: true, lockOnEdit: true },
  { key: 'employeeName', label: '姓名', placeholder: '如 张三，最多 50 字' }
];

const formTip = computed(() =>
  vm.isEdit ? '工号不可改：它是与登录凭据关联的字段，改工号会让历史经手记录对不上人。' : ''
);

onMounted(async () => {
  await Promise.all([vm.load(), vm.loadLookups()]);
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">员工</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ vm.total }} 人</span>
        <el-button type="primary" @click="vm.openCreate()">新建员工</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <DataTable :columns="columns" :rows="vm.rows" :loading="vm.loading" empty-text="还没有维护员工">
        <template #zones="{ row }">
          <template v-if="row.zoneIds.length > 0">
            <el-tag
              v-for="zoneId in row.zoneIds"
              :key="zoneId"
              size="small"
              effect="plain"
              class="wms-zone-tag"
            >{{ vm.zoneLabel(zoneId) }}</el-tag>
          </template>
          <!-- 没有库区意味着领不到任何拣货任务，必须显式提示而不是留空 -->
          <span v-else class="wms-none">未绑定（领不到拣货任务）</span>
        </template>

        <template #actions="{ row }">
          <el-button link type="primary" @click="vm.openEdit(row)">编辑</el-button>
          <el-button link type="primary" @click="vm.openZones(row)">可作业库区</el-button>
          <el-button
            link
            :type="row.isActive ? 'danger' : 'success'"
            :loading="vm.busyId === row.id"
            @click="vm.toggleActive(row)"
          >{{ row.isActive ? '停用' : '启用' }}</el-button>
        </template>
      </DataTable>

      <div class="wms-tip">
        主数据只停用不删除：历史拣货任务与库存流水都引用着操作人，硬删会让这些记录查不出是谁做的。
      </div>
    </div>

    <FormDialog
      v-model="vm.dialogVisible"
      :title="vm.dialogTitle"
      :fields="fields"
      :form="vm.form"
      :errors="vm.fieldErrors"
      :submitting="vm.submitting"
      :is-edit="vm.isEdit"
      :width="'480px'"
      :label-width="'88px'"
      :tip="formTip"
      @submit="vm.submit()"
    />

    <!-- 可作业库区：整体替换语义，按仓库分组勾选 -->
    <el-dialog v-model="vm.zoneDialogVisible" title="可作业库区" width="560px">
      <p class="wms-dialog-hint">
        决定该员工在 PDA 上能看到哪些库区的拣货任务。保存为整体替换：不勾就代表收回权限。
      </p>

      <el-checkbox-group v-model="vm.selectedZoneIds" class="wms-zone-groups">
        <div v-for="group in vm.zoneGroups" :key="group.warehouse.id" class="wms-zone-group">
          <div class="wms-zone-group__title">{{ group.warehouse.warehouseCode }} {{ group.warehouse.warehouseName }}</div>
          <div class="wms-zone-group__items">
            <el-checkbox v-for="zone in group.zones" :key="zone.id" :value="zone.id">
              {{ zone.zoneCode }}（{{ zone.zoneName }}）
            </el-checkbox>
          </div>
        </div>
      </el-checkbox-group>

      <div v-if="vm.zoneGroups.length === 0" class="wms-none">没有可绑定的库区（实体仓下还没有启用库区）</div>

      <template #footer>
        <el-button @click="vm.zoneDialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="vm.zoneSubmitting" @click="vm.submitZones()">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>
