<script setup lang="ts">
import { computed, onMounted, reactive } from 'vue';
import DataTable from '@/components/DataTable.vue';
import FormDialog from '@/components/FormDialog.vue';
import type { FormField } from '@/components/FormDialog.vue';
import { CrudPage } from '@/core/crudPage';
import type { Column, TagSpec } from '@/core/table';
import {
  materialApi,
  type CreateMaterialPayload,
  type UpdateMaterialPayload
} from '@/api/masterData';
import type { MaterialListItem } from '@/api/types';

interface MaterialForm {
  materialCode: string;
  materialName: string;
  baseUnitCode: string;
  isBatchManaged: boolean;
  isShelfLifeManaged: boolean;
  isInspectionExempt: boolean;
  safetyStock: number;
  specification: string;
  remark: string;
}

class MaterialPage extends CrudPage<
  MaterialListItem,
  MaterialForm,
  CreateMaterialPayload,
  UpdateMaterialPayload
> {
  protected readonly entityName = '物料';
  protected readonly api = materialApi;

  keyword = '';
  activeFilter: '' | 'true' | 'false' = '';

  protected listParams(): Record<string, unknown> {
    return {
      keyword: this.keyword || undefined,
      isActive: this.activeFilter === '' ? undefined : this.activeFilter === 'true'
    };
  }

  protected resetFilters(): void {
    this.keyword = '';
    this.activeFilter = '';
  }

  protected emptyForm(): MaterialForm {
    return {
      materialCode: '',
      materialName: '',
      baseUnitCode: 'KG',
      isBatchManaged: false,
      isShelfLifeManaged: false,
      isInspectionExempt: false,
      safetyStock: 0,
      specification: '',
      remark: ''
    };
  }

  protected validate(form: MaterialForm): string | null {
    if (!form.materialName.trim()) return '物料名称不能为空';
    if (!this.isEdit && !form.materialCode.trim()) return '物料编码不能为空';
    return null;
  }

  protected toCreate(form: MaterialForm): CreateMaterialPayload {
    return {
      materialCode: form.materialCode,
      materialName: form.materialName,
      baseUnitCode: form.baseUnitCode,
      isBatchManaged: form.isBatchManaged,
      isShelfLifeManaged: form.isShelfLifeManaged,
      isInspectionExempt: form.isInspectionExempt,
      safetyStock: form.safetyStock,
      specification: form.specification || null,
      remark: form.remark || null
    };
  }

  protected toUpdate(form: MaterialForm): UpdateMaterialPayload {
    return {
      materialName: form.materialName,
      isInspectionExempt: form.isInspectionExempt,
      safetyStock: form.safetyStock,
      specification: form.specification || null,
      remark: form.remark || null
    };
  }
}

const vm = reactive(new MaterialPage());

const columns = computed<Column<MaterialListItem>[]>(() => [
  { key: 'code', label: '编码', prop: 'materialCode', width: 150 },
  { key: 'name', label: '名称', prop: 'materialName', minWidth: 220, tooltip: true },
  { key: 'unit', label: '单位', prop: 'baseUnitCode', width: 90, align: 'center' },
  {
    key: 'batch',
    label: '批次',
    width: 90,
    align: 'center',
    tag: (row) => ({ text: row.isBatchManaged ? '管批次' : '不管', type: row.isBatchManaged ? 'success' : 'info', plain: true })
  },
  {
    key: 'shelfLife',
    label: '效期',
    width: 90,
    align: 'center',
    tag: (row) => ({ text: row.isShelfLifeManaged ? '管效期' : '不管', type: row.isShelfLifeManaged ? 'warning' : 'info', plain: true })
  },
  { key: 'exempt', label: '免检', width: 80, align: 'center', text: (row) => (row.isInspectionExempt ? '是' : '否') },
  {
    key: 'active',
    label: '状态',
    width: 90,
    align: 'center',
    tag: (row): TagSpec => ({ text: row.isActive ? '启用' : '停用', type: row.isActive ? 'success' : 'info' })
  },
  { key: 'actions', label: '操作', width: 90, align: 'center', fixed: 'right', slot: 'actions' }
]);

const fields = computed<FormField[]>(() => [
  { key: 'materialCode', label: '物料编码', placeholder: '如 MAT-005', required: true, lockOnEdit: true },
  { key: 'materialName', label: '物料名称', placeholder: '如 冷轧钢板' },
  {
    key: 'baseUnitCode',
    label: '基本单位',
    placeholder: '如 KG / PCS',
    required: true,
    lockOnEdit: true,
    hint: () => '单位创建后不可改：已有库存按原单位记账，改了会让换算全部失真'
  },
  { key: 'safetyStock', label: '安全库存', type: 'number', min: 0, precision: 4, step: 1 },
  { key: 'isBatchManaged', label: '管批次', type: 'switch', lockOnEdit: true },
  { key: 'isShelfLifeManaged', label: '管效期', type: 'switch', lockOnEdit: true },
  { key: 'isInspectionExempt', label: '免检', type: 'switch' },
  { key: 'specification', label: '规格', placeholder: '可不填' },
  { key: 'remark', label: '备注', type: 'textarea', placeholder: '可不填' }
]);

onMounted(() => void vm.load());
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">物料主数据</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ vm.total }} 条</span>
        <el-button type="primary" @click="vm.openCreate()">新建物料</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-input
          v-model="vm.keyword"
          placeholder="物料编码或名称"
          clearable
          style="width: 240px"
          @keyup.enter="vm.load()"
        />
        <el-select v-model="vm.activeFilter" placeholder="启用状态" clearable style="width: 140px">
          <el-option label="启用" value="true" />
          <el-option label="停用" value="false" />
        </el-select>
        <el-button type="primary" @click="vm.load()">查询</el-button>
        <el-button @click="vm.reset()">重置</el-button>
      </div>

      <DataTable
        :columns="columns"
        :rows="vm.pagedRows"
        :loading="vm.loading"
        empty-text="没有符合条件的物料，试试清空筛选条件"
      >
        <template #actions="{ row }">
          <el-button link type="primary" @click="vm.openEdit(row)">编辑</el-button>
        </template>
      </DataTable>

      <div class="wms-pagination">
        <el-pagination
          v-model:current-page="vm.page"
          v-model:page-size="vm.pageSize"
          :total="vm.total"
          :page-sizes="[20, 50, 100]"
          layout="total, sizes, prev, pager, next"
        />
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
      :width="'520px'"
      @submit="vm.submit()"
    />
  </div>
</template>
