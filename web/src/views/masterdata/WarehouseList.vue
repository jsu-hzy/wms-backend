<script setup lang="ts">
import { computed, onMounted, reactive } from 'vue';
import DataTable from '@/components/DataTable.vue';
import FormDialog from '@/components/FormDialog.vue';
import type { FormField } from '@/components/FormDialog.vue';
import { CrudPage } from '@/core/crudPage';
import type { Column } from '@/core/table';
import { formatCapacity } from '@/core/format';
import {
  locationApi,
  warehouseApi,
  zoneApi,
  type CreateLocationPayload,
  type CreateWarehousePayload,
  type CreateZonePayload,
  type UpdateLocationPayload,
  type UpdateWarehousePayload,
  type UpdateZonePayload
} from '@/api/masterData';
import { ElMessage } from 'element-plus';
import { extractMessage } from '@/api/http';
import { useCatalogStore } from '@/stores/catalog';
import type { LocationDto, WarehouseDto, ZoneDto } from '@/api/types';

/**
 * 仓库 → 库区 → 货位，三层归属写在一个页面里。
 * 三套「列表 + 表单 + 停用」是同一个流程，各写一遍就是三份重复，
 * 所以三个实体各自继承 CrudPage，只声明自己的表单与提交映射。
 */
const catalog = useCatalogStore();

type TabName = 'warehouse' | 'zone' | 'location';
const activeTab = reactive<{ name: TabName }>({ name: 'warehouse' });

/**
 * 库区类型不只是分类，它决定系统行为：
 * 1 收货区 → 收货暂存位从这里解析，缺了就无法点收
 * 6 在途区 → 发货转在途的落点，缺了就无法发货
 * 所以下拉必须带用途说明，不能只给六个数字。
 */
const ZONE_TYPES = [
  { value: 1, label: '收货区', hint: '收货暂存位从这个区解析（取第一个启用货位），缺了就无法点收' },
  { value: 2, label: '存储区', hint: '常规存储，不直接参与派工' },
  { value: 3, label: '拣货区', hint: '拣货任务按库区派工，决定拣货员能看到哪些任务' },
  { value: 4, label: '发货区', hint: '发货集货区' },
  { value: 5, label: '不良品区', hint: '隔离不良品，不参与可用库存分配' },
  { value: 6, label: '在途区', hint: '发货在途专用，由系统预置在在途虚仓下，日常不要新建' }
];

const ZONE_TYPE_LABEL: Record<number, string> = Object.fromEntries(
  ZONE_TYPES.map((item) => [item.value, item.label])
);

function zoneTypeLabel(value: number): string {
  return ZONE_TYPE_LABEL[value] ?? String(value);
}

/** 在途虚拟仓不参与货位管理：库区/货位的所属仓库下拉必须过滤掉它。 */
function physicalWarehouses(): WarehouseDto[] {
  return catalog.warehouses.filter((item) => !item.isVirtual);
}

function warehouseOptions(): { label: string; value: number }[] {
  return physicalWarehouses().map((item) => ({
    label: `${item.warehouseCode} ${item.warehouseName}`,
    value: item.id
  }));
}

// ── 仓库 ──────────────────────────────────────────────

interface WarehouseForm {
  warehouseCode: string;
  warehouseName: string;
}

class WarehousePage extends CrudPage<WarehouseDto, WarehouseForm, CreateWarehousePayload, UpdateWarehousePayload> {
  protected readonly entityName = '仓库';
  protected readonly api = warehouseApi;

  protected get createdMessage(): string {
    return '仓库已创建';
  }

  protected emptyForm(): WarehouseForm {
    return { warehouseCode: '', warehouseName: '' };
  }

  protected fromRow(row: WarehouseDto): Partial<WarehouseForm> {
    return { warehouseCode: row.warehouseCode, warehouseName: row.warehouseName };
  }

  protected validate(form: WarehouseForm): string | null {
    if (!form.warehouseName.trim()) return '仓库名称不能为空';
    if (!this.isEdit && !form.warehouseCode.trim()) return '仓库编码不能为空';
    return null;
  }

  protected toCreate(form: WarehouseForm): CreateWarehousePayload {
    // 固定 false：在途仓不是真仓库，不参与货位管理、报表也要排除，
    // 让用户随手勾出第二个「在途仓」，总库存会被算两遍且很难发现。
    return { warehouseCode: form.warehouseCode, warehouseName: form.warehouseName, isVirtual: false };
  }

  protected toUpdate(form: WarehouseForm): UpdateWarehousePayload {
    return { warehouseName: form.warehouseName };
  }

  protected stopHint(row: WarehouseDto): string {
    return `停用后该仓库不能再被收货/要料单选用（若下面还有启用的库区，后端会拒绝）。确认停用「${row.warehouseCode}」？`;
  }

  async load(): Promise<void> {
    this.loading = true;
    try {
      await catalog.reload();
      this.rows = catalog.warehouses;
    } catch (error) {
      ElMessage.error(extractMessage(error, '加载仓库失败'));
    } finally {
      this.loading = false;
    }
  }
}

// ── 库区 ──────────────────────────────────────────────

interface ZoneForm {
  zoneCode: string;
  zoneName: string;
  warehouseId: number | undefined;
  zoneType: number;
}

class ZonePage extends CrudPage<ZoneDto, ZoneForm, CreateZonePayload, UpdateZonePayload> {
  protected readonly entityName = '库区';
  protected readonly api = zoneApi;

  warehouseFilter: number | '' = '';

  protected get createdMessage(): string {
    return '库区已创建';
  }

  protected emptyForm(): ZoneForm {
    return {
      zoneCode: '',
      zoneName: '',
      warehouseId: physicalWarehouses()[0]?.id,
      zoneType: 2
    };
  }

  protected fromRow(row: ZoneDto): Partial<ZoneForm> {
    return {
      zoneCode: row.zoneCode,
      zoneName: row.zoneName,
      warehouseId: row.warehouseId,
      zoneType: row.zoneType
    };
  }

  protected resetFilters(): void {
    this.warehouseFilter = '';
  }

  protected validate(form: ZoneForm): string | null {
    if (!form.zoneName.trim()) return '库区名称不能为空';
    if (!this.isEdit && !form.zoneCode.trim()) return '库区编码不能为空';
    if (!form.warehouseId) return '请选择所属仓库';
    return null;
  }

  protected toCreate(form: ZoneForm): CreateZonePayload {
    return {
      zoneCode: form.zoneCode,
      zoneName: form.zoneName,
      warehouseId: form.warehouseId as number,
      zoneType: form.zoneType
    };
  }

  protected toUpdate(form: ZoneForm): UpdateZonePayload {
    // 所属仓库不可改：改归属会让已存在的货位与在库库存指向另一座仓，属于数据迁移
    return { zoneName: form.zoneName, zoneType: form.zoneType };
  }

  protected stopHint(row: ZoneDto): string {
    return `停用后该库区下的货位不能再收发货。确认停用「${row.zoneCode}」？`;
  }

  get rows_(): ZoneDto[] {
    if (this.warehouseFilter === '') return this.rows;
    return this.rows.filter((item) => item.warehouseId === this.warehouseFilter);
  }

  async load(): Promise<void> {
    this.loading = true;
    try {
      await catalog.reload();
      this.rows = catalog.zones;
    } catch (error) {
      ElMessage.error(extractMessage(error, '加载库区失败'));
    } finally {
      this.loading = false;
    }
  }
}

// ── 货位 ──────────────────────────────────────────────

interface LocationForm {
  locationCode: string;
  warehouseId: number | undefined;
  zoneId: number | undefined;
  maxCapacity: number;
  isMixAllowed: boolean;
  pickSequence: number;
}

class LocationPage extends CrudPage<LocationDto, LocationForm, CreateLocationPayload, UpdateLocationPayload> {
  protected readonly entityName = '货位';
  protected readonly api = locationApi;

  zoneFilter: number | '' = '';

  protected get createdMessage(): string {
    return '货位已创建';
  }

  protected emptyForm(): LocationForm {
    return {
      locationCode: '',
      warehouseId: physicalWarehouses()[0]?.id,
      zoneId: undefined,
      maxCapacity: 0,
      isMixAllowed: true,
      pickSequence: 0
    };
  }

  protected fromRow(row: LocationDto): Partial<LocationForm> {
    const zone = catalog.zones.find((item) => item.id === row.zoneId);
    return {
      locationCode: row.locationCode,
      warehouseId: zone?.warehouseId,
      zoneId: row.zoneId,
      maxCapacity: row.maxCapacity,
      isMixAllowed: row.isMixAllowed,
      pickSequence: row.pickSequence
    };
  }

  protected resetFilters(): void {
    this.zoneFilter = '';
  }

  protected validate(form: LocationForm): string | null {
    if (!this.isEdit && !form.locationCode.trim()) return '货位编码不能为空';
    if (!form.zoneId) return '请选择所属库区';
    return null;
  }

  protected toCreate(form: LocationForm): CreateLocationPayload {
    return {
      locationCode: form.locationCode,
      zoneId: form.zoneId as number,
      maxCapacity: form.maxCapacity,
      isMixAllowed: form.isMixAllowed,
      pickSequence: form.pickSequence
    };
  }

  protected toUpdate(form: LocationForm): UpdateLocationPayload {
    // 编码与所属库区不可改：移动货位等于把库存搬走，属于移库业务而不是主数据维护
    return {
      maxCapacity: form.maxCapacity,
      isMixAllowed: form.isMixAllowed,
      pickSequence: form.pickSequence
    };
  }

  protected stopHint(row: LocationDto): string {
    return `停用后该货位不能再收发货。确认停用「${row.locationCode}」？`;
  }

  /** 换了仓库必须清空库区，否则会存到另一个仓的库区下面。 */
  onWarehouseChange(): void {
    this.form.zoneId = undefined;
  }

  get zonesOfWarehouse(): ZoneDto[] {
    const warehouseId = this.form.warehouseId;
    return warehouseId ? catalog.zones.filter((item) => item.warehouseId === warehouseId) : [];
  }

  get filteredRows(): LocationDto[] {
    if (this.zoneFilter === '') return this.rows;
    return this.rows.filter((item) => item.zoneId === this.zoneFilter);
  }

  async load(): Promise<void> {
    this.loading = true;
    try {
      await catalog.reload();
      this.rows = catalog.locations;
    } catch (error) {
      ElMessage.error(extractMessage(error, '加载货位失败'));
    } finally {
      this.loading = false;
    }
  }
}

const warehousePage = reactive(new WarehousePage());
const zonePage = reactive(new ZonePage());
const locationPage = reactive(new LocationPage());

// ── 列声明 ────────────────────────────────────────────

const statusTag = (row: { isActive: boolean }) => ({
  text: row.isActive ? '启用' : '停用',
  type: row.isActive ? ('success' as const) : ('info' as const)
});

const warehouseColumns: Column<WarehouseDto>[] = [
  { key: 'code', label: '编码', prop: 'warehouseCode', width: 160 },
  { key: 'name', label: '名称', prop: 'warehouseName', minWidth: 220, tooltip: true },
  {
    key: 'type',
    label: '类型',
    width: 150,
    align: 'center',
    // 在途虚拟仓必须显式标出来：报表统计要排除它，否则会虚增在库量
    tag: (row) => ({
      text: row.isVirtual ? '在途虚拟仓' : '实体仓',
      type: row.isVirtual ? 'warning' : 'info',
      plain: true
    })
  },
  { key: 'active', label: '状态', width: 100, align: 'center', tag: statusTag },
  { key: 'actions', label: '操作', width: 150, align: 'center', fixed: 'right', slot: 'actions' }
];

const zoneColumns: Column<ZoneDto>[] = [
  { key: 'code', label: '编码', prop: 'zoneCode', width: 150 },
  { key: 'name', label: '名称', prop: 'zoneName', minWidth: 180, tooltip: true },
  {
    key: 'type',
    label: '类型',
    width: 120,
    align: 'center',
    tag: (row) => ({
      text: zoneTypeLabel(row.zoneType),
      type: row.zoneType === 1 || row.zoneType === 6 ? 'warning' : 'info',
      plain: true
    })
  },
  {
    key: 'warehouse',
    label: '所属仓库',
    width: 140,
    text: (row) => catalog.warehouseLabel(row.warehouseId)
  },
  { key: 'active', label: '状态', width: 100, align: 'center', tag: statusTag },
  { key: 'actions', label: '操作', width: 150, align: 'center', fixed: 'right', slot: 'actions' }
];

const locationColumns: Column<LocationDto>[] = [
  { key: 'code', label: '编码', prop: 'locationCode', width: 180, tooltip: true },
  {
    key: 'warehouse',
    label: '所属仓库',
    width: 140,
    text: (row) => {
      const zone = catalog.zones.find((item) => item.id === row.zoneId);
      return zone ? catalog.warehouseLabel(zone.warehouseId) : '—';
    }
  },
  { key: 'zone', label: '所属库区', width: 150, text: (row) => catalog.zoneLabel(row.zoneId) },
  { key: 'capacity', label: '容量上限', width: 130, align: 'right', num: (row) => formatCapacity(row.maxCapacity) },
  { key: 'mix', label: '混放', width: 90, align: 'center', text: (row) => (row.isMixAllowed ? '允许' : '禁止') },
  { key: 'sequence', label: '拣货顺序', prop: 'pickSequence', width: 110, align: 'center' },
  { key: 'active', label: '状态', width: 100, align: 'center', tag: statusTag },
  { key: 'actions', label: '操作', width: 150, align: 'center', fixed: 'right', slot: 'actions' }
];

// ── 表单声明 ──────────────────────────────────────────

const warehouseFields: FormField[] = [
  { key: 'warehouseCode', label: '仓库编码', placeholder: '如 WH-02，最多 16 字', required: true, lockOnEdit: true },
  { key: 'warehouseName', label: '仓库名称', placeholder: '如 二号成品仓，最多 64 字' }
];

const zoneFields = computed<FormField[]>(() => [
  { key: 'zoneCode', label: '库区编码', placeholder: '如 Z-A，最多 16 字', required: true, lockOnEdit: true },
  { key: 'zoneName', label: '库区名称', placeholder: '如 A 区存储，最多 64 字' },
  {
    key: 'warehouseId',
    label: '所属仓库',
    type: 'select',
    required: true,
    lockOnEdit: true,
    options: warehouseOptions(),
    hint: () => (zonePage.isEdit ? '所属仓库不可改：改归属等于把已有货位和库存搬到另一座仓，属于移库业务而不是主数据维护。' : '')
  },
  {
    key: 'zoneType',
    label: '库区类型',
    type: 'select',
    options: ZONE_TYPES.map((item) => ({ label: item.label, value: item.value })),
    hint: (form) => ZONE_TYPES.find((item) => item.value === form.zoneType)?.hint ?? ''
  }
]);

const locationFields = computed<FormField[]>(() => [
  {
    key: 'locationCode',
    label: '货位编码',
    placeholder: '如 A-01-01-01，最多 32 字',
    required: true,
    lockOnEdit: true
  },
  {
    key: 'warehouseId',
    label: '所属仓库',
    type: 'select',
    lockOnEdit: true,
    options: warehouseOptions(),
    onChange: () => locationPage.onWarehouseChange()
  },
  {
    key: 'zoneId',
    label: '所属库区',
    type: 'select',
    required: true,
    lockOnEdit: true,
    placeholder: '先选仓库，再选库区',
    options: locationPage.zonesOfWarehouse.map((zone) => ({
      label: `${zone.zoneCode} ${zone.zoneName}`,
      value: zone.id
    })),
    hint: () => (locationPage.isEdit ? '编码与所属库区不可改：换库区等于把库存搬到另一个位置，应该走移库业务而不是改主数据。' : '')
  },
  {
    key: 'maxCapacity',
    label: '容量上限',
    type: 'number',
    min: 0,
    precision: 4,
    step: 1,
    hint: () => '0 表示不限'
  },
  { key: 'isMixAllowed', label: '允许混放', type: 'switch', hint: () => '关闭后该货位只能放同一物料同一批次' },
  { key: 'pickSequence', label: '拣货顺序', type: 'number', min: 0, step: 1, hint: () => '越小越先拣；收货暂存位取收货区里最小者' }
]);

const zoneFilterOptions = computed(() =>
  physicalWarehouses().map((item) => ({ label: item.warehouseCode, value: item.id }))
);

const locationZoneOptions = computed(() =>
  catalog.zones
    .filter((zone) => physicalWarehouses().some((wh) => wh.id === zone.warehouseId))
    .map((zone) => ({ label: `${catalog.warehouseLabel(zone.warehouseId)} / ${zone.zoneCode}`, value: zone.id }))
);

onMounted(async () => {
  await catalog.reload();
  warehousePage.rows = catalog.warehouses;
  zonePage.rows = catalog.zones;
  locationPage.rows = catalog.locations;
});
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">仓库与库区</h2>
      <span class="wms-page__meta">仓库 → 库区 → 货位，三层自上而下归属</span>
    </div>

    <div class="wms-panel">
      <el-tabs v-model="activeTab.name">
        <!-- ── 仓库 ────────────────────────────────── -->
        <el-tab-pane label="仓库" name="warehouse">
          <div class="wms-filter">
            <span class="wms-page__meta">共 {{ warehousePage.total }} 个仓库</span>
            <el-button type="primary" class="wms-filter__right" @click="warehousePage.openCreate()">新建仓库</el-button>
          </div>

          <DataTable
            :columns="warehouseColumns"
            :rows="warehousePage.rows"
            empty-text="还没有维护仓库"
          >
            <template #actions="{ row }">
              <el-button link type="primary" @click="warehousePage.openEdit(row)">编辑</el-button>
              <el-button
                link
                :type="row.isActive ? 'danger' : 'success'"
                :loading="warehousePage.busyId === row.id"
                @click="warehousePage.toggleActive(row)"
              >{{ row.isActive ? '停用' : '启用' }}</el-button>
            </template>
          </DataTable>

          <div class="wms-tip">
            主数据只停用不删除：历史单据引用着这些仓库，硬删会让旧单据查不出仓库名。
            在途仓由系统预置，不在此处新建。
          </div>
        </el-tab-pane>

        <!-- ── 库区 ────────────────────────────────── -->
        <el-tab-pane label="库区" name="zone">
          <div class="wms-filter">
            <el-select v-model="zonePage.warehouseFilter" placeholder="全部仓库" clearable style="width: 200px">
              <el-option
                v-for="option in zoneFilterOptions"
                :key="option.value"
                :label="option.label"
                :value="option.value"
              />
            </el-select>
            <el-button type="primary" @click="zonePage.openCreate()">新建库区</el-button>
            <span class="wms-page__meta">共 {{ zonePage.rows_.length }} 个库区</span>
          </div>

          <DataTable
            :columns="zoneColumns"
            :rows="zonePage.rows_"
            empty-text="该仓库下还没有库区"
          >
            <template #actions="{ row }">
              <el-button link type="primary" @click="zonePage.openEdit(row)">编辑</el-button>
              <el-button
                link
                :type="row.isActive ? 'danger' : 'success'"
                :loading="zonePage.busyId === row.id"
                @click="zonePage.toggleActive(row)"
              >{{ row.isActive ? '停用' : '启用' }}</el-button>
            </template>
          </DataTable>

          <div class="wms-tip">
            库区类型决定系统行为：收货区是收货暂存位的来源，在途区是发货落点，两者缺失会直接导致对应环节不可用。
          </div>
        </el-tab-pane>

        <!-- ── 货位 ────────────────────────────────── -->
        <el-tab-pane label="货位" name="location">
          <div class="wms-filter">
            <el-select v-model="locationPage.zoneFilter" placeholder="全部库区" clearable style="width: 240px">
              <el-option
                v-for="option in locationZoneOptions"
                :key="option.value"
                :label="option.label"
                :value="option.value"
              />
            </el-select>
            <el-button type="primary" @click="locationPage.openCreate()">新建货位</el-button>
            <span class="wms-page__meta">共 {{ locationPage.filteredRows.length }} 个货位</span>
          </div>

          <DataTable
            :columns="locationColumns"
            :rows="locationPage.filteredRows"
            empty-text="该库区下还没有货位"
          >
            <template #actions="{ row }">
              <el-button link type="primary" @click="locationPage.openEdit(row)">编辑</el-button>
              <el-button
                link
                :type="row.isActive ? 'danger' : 'success'"
                :loading="locationPage.busyId === row.id"
                @click="locationPage.toggleActive(row)"
              >{{ row.isActive ? '停用' : '启用' }}</el-button>
            </template>
          </DataTable>

          <div class="wms-tip">
            拣货顺序越小越先拣（0 表示未设置）。收货暂存位取收货区里拣货顺序最小的那个货位。
          </div>
        </el-tab-pane>
      </el-tabs>
    </div>

    <FormDialog
      v-model="warehousePage.dialogVisible"
      :title="warehousePage.dialogTitle"
      :fields="warehouseFields"
      :form="warehousePage.form"
      :errors="warehousePage.fieldErrors"
      :submitting="warehousePage.submitting"
      :is-edit="warehousePage.isEdit"
      :width="'480px'"
      :label-width="'88px'"
      tip="这里创建的始终是实体仓。在途仓不参与货位管理、报表必须排除，勾错会让总库存把在途算两遍，所以不开放此选项。"
      @submit="warehousePage.submit()"
    />

    <FormDialog
      v-model="zonePage.dialogVisible"
      :title="zonePage.dialogTitle"
      :fields="zoneFields"
      :form="zonePage.form"
      :errors="zonePage.fieldErrors"
      :submitting="zonePage.submitting"
      :is-edit="zonePage.isEdit"
      @submit="zonePage.submit()"
    />

    <FormDialog
      v-model="locationPage.dialogVisible"
      :title="locationPage.dialogTitle"
      :fields="locationFields"
      :form="locationPage.form"
      :errors="locationPage.fieldErrors"
      :submitting="locationPage.submitting"
      :is-edit="locationPage.isEdit"
      @submit="locationPage.submit()"
    />
  </div>
</template>
