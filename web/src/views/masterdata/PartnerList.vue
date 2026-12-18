<script setup lang="ts">
import { computed, onMounted, reactive } from 'vue';
import DataTable from '@/components/DataTable.vue';
import FormDialog from '@/components/FormDialog.vue';
import type { FormField } from '@/components/FormDialog.vue';
import { CrudPage } from '@/core/crudPage';
import type { Column } from '@/core/table';
import { partnerApi, type CreatePartnerPayload, type UpdatePartnerPayload } from '@/api/masterData';
import { PARTNER_TYPE_LABEL, type PartnerDto } from '@/api/types';

interface PartnerForm {
  partnerCode: string;
  partnerName: string;
  partnerType: number;
  contactPerson: string;
  contactPhone: string;
  address: string;
}

class PartnerPage extends CrudPage<PartnerDto, PartnerForm, CreatePartnerPayload, UpdatePartnerPayload> {
  protected readonly entityName = '往来单位';
  protected readonly api = partnerApi;

  typeFilter: number | '' = '';

  protected get createdMessage(): string {
    return '往来单位已创建';
  }

  protected listParams(): Record<string, unknown> {
    return { partnerType: this.typeFilter === '' ? undefined : this.typeFilter };
  }

  protected resetFilters(): void {
    this.typeFilter = '';
  }

  protected emptyForm(): PartnerForm {
    return {
      partnerCode: '',
      partnerName: '',
      partnerType: 1,
      contactPerson: '',
      contactPhone: '',
      address: ''
    };
  }

  protected fromRow(row: PartnerDto): Partial<PartnerForm> {
    return {
      partnerCode: row.partnerCode,
      partnerName: row.partnerName,
      partnerType: row.partnerType,
      contactPerson: row.contactPerson ?? '',
      contactPhone: row.contactPhone ?? '',
      // 列表 DTO 不含地址，编辑时无法回显；留空表示按空值保存
      address: ''
    };
  }

  protected validate(form: PartnerForm): string | null {
    if (!form.partnerName.trim()) return '往来单位名称不能为空';
    if (!this.isEdit && !form.partnerCode.trim()) return '往来单位编码不能为空';
    return null;
  }

  private payload(form: PartnerForm): UpdatePartnerPayload {
    return {
      partnerName: form.partnerName,
      partnerType: form.partnerType,
      contactPerson: form.contactPerson || null,
      contactPhone: form.contactPhone || null,
      address: form.address || null
    };
  }

  protected toCreate(form: PartnerForm): CreatePartnerPayload {
    return { partnerCode: form.partnerCode, ...this.payload(form) };
  }

  protected toUpdate(form: PartnerForm): UpdatePartnerPayload {
    return this.payload(form);
  }
}

const vm = reactive(new PartnerPage());

const columns: Column<PartnerDto>[] = [
  { key: 'code', label: '编码', prop: 'partnerCode', width: 150 },
  { key: 'name', label: '名称', prop: 'partnerName', minWidth: 220, tooltip: true },
  {
    key: 'type',
    label: '角色',
    width: 150,
    align: 'center',
    tag: (row) => ({ text: PARTNER_TYPE_LABEL[row.partnerType] ?? String(row.partnerType), type: 'info', plain: true })
  },
  { key: 'contact', label: '联系人', prop: 'contactPerson', width: 140 },
  { key: 'phone', label: '电话', prop: 'contactPhone', width: 160 },
  {
    key: 'active',
    label: '状态',
    width: 100,
    align: 'center',
    tag: (row) => ({ text: row.isActive ? '启用' : '停用', type: row.isActive ? 'success' : 'info' })
  },
  { key: 'actions', label: '操作', width: 90, align: 'center', fixed: 'right', slot: 'actions' }
];

const fields: FormField[] = [
  { key: 'partnerCode', label: '单位编码', placeholder: '如 SUP-005', required: true, lockOnEdit: true },
  { key: 'partnerName', label: '单位名称', placeholder: '如 长沙钢铁有限公司' },
  {
    key: 'partnerType',
    label: '角色',
    type: 'radio',
    options: [
      { label: '供应商', value: 1 },
      { label: '客户', value: 2 },
      { label: '两者', value: 3 }
    ]
  },
  { key: 'contactPerson', label: '联系人', placeholder: '可不填，最多 50 字' },
  { key: 'contactPhone', label: '联系电话', placeholder: '可不填，最多 32 字' },
  { key: 'address', label: '地址', type: 'textarea', placeholder: '可不填，最多 200 字' }
];

const editTip = computed(() => (vm.isEdit ? '列表接口不返回地址，编辑时留空表示按空值保存' : ''));

onMounted(() => void vm.load());
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">往来单位</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ vm.total }} 条</span>
        <el-button type="primary" @click="vm.openCreate()">新建往来单位</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="vm.typeFilter" placeholder="角色" clearable style="width: 160px">
          <el-option label="供应商" :value="1" />
          <el-option label="客户" :value="2" />
        </el-select>
        <el-button type="primary" @click="vm.load()">查询</el-button>
        <el-button @click="vm.reset()">重置</el-button>
        <span class="wms-tip">查供应商/客户时会自动包含「两者都是」的单位</span>
      </div>

      <DataTable
        :columns="columns"
        :rows="vm.rows"
        :loading="vm.loading"
        empty-text="没有符合条件的往来单位"
      >
        <template #actions="{ row }">
          <el-button link type="primary" @click="vm.openEdit(row)">编辑</el-button>
        </template>
      </DataTable>
    </div>

    <FormDialog
      v-model="vm.dialogVisible"
      :title="vm.dialogTitle"
      :fields="fields"
      :form="vm.form"
      :errors="vm.fieldErrors"
      :submitting="vm.submitting"
      :is-edit="vm.isEdit"
      :tip="editTip"
      @submit="vm.submit()"
    />
  </div>
</template>
