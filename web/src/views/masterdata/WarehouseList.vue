<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import {
  listWarehouses,
  createWarehouse,
  updateWarehouse,
  setWarehouseActive,
  listZones,
  createZone,
  updateZone,
  setZoneActive,
  listLocations,
  createLocation,
  updateLocation,
  setLocationActive
} from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import type { LocationDto, WarehouseDto, ZoneDto } from '@/api/types';

type TabName = 'warehouse' | 'zone' | 'location';

const activeTab = ref<TabName>('warehouse');

const warehouses = ref<WarehouseDto[]>([]);
const zones = ref<ZoneDto[]>([]);
const locations = ref<LocationDto[]>([]);
const loading = ref(false);
const busyId = ref<number | null>(null);

/** 在途虚拟仓不参与货位管理：库区/货位的所属仓库下拉必须过滤掉它 */
const physicalWarehouses = computed(() => warehouses.value.filter((item) => !item.isVirtual));

const zoneFilter = ref<number | ''>('');
const locationZoneFilter = ref<number | ''>('');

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

const currentZoneHint = computed(
  () => ZONE_TYPES.find((item) => item.value === zoneForm.zoneType)?.hint ?? ''
);

// ── 通用 ──────────────────────────────────────────────

const warehouseById = computed(() => new Map(warehouses.value.map((item) => [item.id, item])));
const zoneById = computed(() => new Map(zones.value.map((item) => [item.id, item])));

function warehouseLabel(id: number): string {
  return warehouseById.value.get(id)?.warehouseCode ?? `#${id}`;
}

function zoneLabel(id: number): string {
  return zoneById.value.get(id)?.zoneCode ?? `#${id}`;
}

/** 库区下拉用「仓库/库区」两级显示，避免同编码库区在不同仓库下看混 */
function zoneOptionLabel(zone: ZoneDto): string {
  return `${warehouseLabel(zone.warehouseId)} / ${zone.zoneCode}`;
}

async function loadAll(): Promise<void> {
  loading.value = true;
  try {
    const [warehouseList, zoneList, locationList] = await Promise.all([
      listWarehouses(),
      listZones(),
      listLocations()
    ]);
    warehouses.value = warehouseList;
    zones.value = zoneList;
    locations.value = locationList;
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载主数据失败'));
  } finally {
    loading.value = false;
  }
}

async function refreshWarehouses(): Promise<void> {
  warehouses.value = await listWarehouses();
}

async function refreshZones(): Promise<void> {
  zones.value = await listZones();
  // 库区变了，货位列表里的库区名也要跟着更新
  locations.value = await listLocations();
}

async function refreshLocations(): Promise<void> {
  locations.value = await listLocations();
}

// ── 仓库 ──────────────────────────────────────────────

const warehouseDialog = ref(false);
const warehouseSubmitting = ref(false);
const editingWarehouseId = ref<number | null>(null);
const warehouseErrors = ref<Record<string, string[]>>({});

const warehouseForm = reactive({ warehouseCode: '', warehouseName: '' });
const isEditWarehouse = computed(() => editingWarehouseId.value !== null);

function openWarehouseCreate(): void {
  editingWarehouseId.value = null;
  warehouseForm.warehouseCode = '';
  warehouseForm.warehouseName = '';
  warehouseErrors.value = {};
  warehouseDialog.value = true;
}

function openWarehouseEdit(row: WarehouseDto): void {
  editingWarehouseId.value = row.id;
  warehouseForm.warehouseCode = row.warehouseCode;
  warehouseForm.warehouseName = row.warehouseName;
  warehouseErrors.value = {};
  warehouseDialog.value = true;
}

async function submitWarehouse(): Promise<void> {
  warehouseErrors.value = {};

  if (!warehouseForm.warehouseName.trim()) {
    ElMessage.warning('仓库名称不能为空');
    return;
  }

  if (!isEditWarehouse.value && !warehouseForm.warehouseCode.trim()) {
    ElMessage.warning('仓库编码不能为空');
    return;
  }

  warehouseSubmitting.value = true;
  try {
    if (isEditWarehouse.value) {
      await updateWarehouse(editingWarehouseId.value!, { warehouseName: warehouseForm.warehouseName });
      ElMessage.success('已保存');
    } else {
      await createWarehouse({
        warehouseCode: warehouseForm.warehouseCode,
        warehouseName: warehouseForm.warehouseName,
        // 固定 false：在途仓不是真仓库，不参与货位管理，报表也要排除它。
        // 让用户随手勾出第二个「在途仓」，总库存会被算两遍且很难发现。
        isVirtual: false
      });
      ElMessage.success('仓库已创建');
    }

    warehouseDialog.value = false;
    await refreshWarehouses();
  } catch (error) {
    warehouseErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '保存失败'));
  } finally {
    warehouseSubmitting.value = false;
  }
}

async function toggleWarehouse(row: WarehouseDto): Promise<void> {
  const next = !row.isActive;

  try {
    await ElMessageBox.confirm(
      next
        ? `确认启用仓库「${row.warehouseCode}」？`
        : `停用后该仓库不能再被收货/要料单选用（若下面还有启用的库区，后端会拒绝）。确认停用「${row.warehouseCode}」？`,
      next ? '启用仓库' : '停用仓库',
      { type: 'warning', confirmButtonText: next ? '确认启用' : '确认停用', cancelButtonText: '取消' }
    );
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await setWarehouseActive(row.id, next);
    ElMessage.success(next ? '已启用' : '已停用');
    await refreshWarehouses();
  } catch (error) {
    ElMessage.error(extractMessage(error, '操作失败'));
  } finally {
    busyId.value = null;
  }
}

// ── 库区 ──────────────────────────────────────────────

const zoneDialog = ref(false);
const zoneSubmitting = ref(false);
const editingZoneId = ref<number | null>(null);
const zoneErrors = ref<Record<string, string[]>>({});

const zoneForm = reactive({
  zoneCode: '',
  zoneName: '',
  warehouseId: undefined as number | undefined,
  zoneType: 2
});

const isEditZone = computed(() => editingZoneId.value !== null);

const filteredZones = computed(() =>
  zoneFilter.value === '' ? zones.value : zones.value.filter((item) => item.warehouseId === zoneFilter.value)
);

function openZoneCreate(): void {
  editingZoneId.value = null;
  zoneForm.zoneCode = '';
  zoneForm.zoneName = '';
  zoneForm.warehouseId = physicalWarehouses.value[0]?.id;
  zoneForm.zoneType = 2;
  zoneErrors.value = {};
  zoneDialog.value = true;
}

function openZoneEdit(row: ZoneDto): void {
  editingZoneId.value = row.id;
  zoneForm.zoneCode = row.zoneCode;
  zoneForm.zoneName = row.zoneName;
  zoneForm.warehouseId = row.warehouseId;
  zoneForm.zoneType = row.zoneType;
  zoneErrors.value = {};
  zoneDialog.value = true;
}

async function submitZone(): Promise<void> {
  zoneErrors.value = {};

  if (!zoneForm.zoneName.trim()) {
    ElMessage.warning('库区名称不能为空');
    return;
  }

  if (!isEditZone.value && !zoneForm.zoneCode.trim()) {
    ElMessage.warning('库区编码不能为空');
    return;
  }

  if (!zoneForm.warehouseId) {
    ElMessage.warning('请选择所属仓库');
    return;
  }

  zoneSubmitting.value = true;
  try {
    if (isEditZone.value) {
      // 所属仓库不可改：改归属会让已存在的货位与在库库存指向另一座仓，属于数据迁移
      await updateZone(editingZoneId.value!, {
        zoneName: zoneForm.zoneName,
        zoneType: zoneForm.zoneType
      });
      ElMessage.success('已保存');
    } else {
      await createZone({
        zoneCode: zoneForm.zoneCode,
        zoneName: zoneForm.zoneName,
        warehouseId: zoneForm.warehouseId,
        zoneType: zoneForm.zoneType
      });
      ElMessage.success('库区已创建');
    }

    zoneDialog.value = false;
    await refreshZones();
  } catch (error) {
    zoneErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '保存失败'));
  } finally {
    zoneSubmitting.value = false;
  }
}

async function toggleZone(row: ZoneDto): Promise<void> {
  const next = !row.isActive;

  try {
    await ElMessageBox.confirm(
      next ? `确认启用库区「${row.zoneCode}」？` : `停用后该库区下的货位不能再收发货。确认停用「${row.zoneCode}」？`,
      next ? '启用库区' : '停用库区',
      { type: 'warning', confirmButtonText: next ? '确认启用' : '确认停用', cancelButtonText: '取消' }
    );
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await setZoneActive(row.id, next);
    ElMessage.success(next ? '已启用' : '已停用');
    await refreshZones();
  } catch (error) {
    ElMessage.error(extractMessage(error, '操作失败'));
  } finally {
    busyId.value = null;
  }
}

// ── 货位 ──────────────────────────────────────────────

const locationDialog = ref(false);
const locationSubmitting = ref(false);
const editingLocationId = ref<number | null>(null);
const locationErrors = ref<Record<string, string[]>>({});

const locationForm = reactive({
  locationCode: '',
  warehouseId: undefined as number | undefined,
  zoneId: undefined as number | undefined,
  maxCapacity: 0,
  isMixAllowed: true,
  pickSequence: 0
});

const isEditLocation = computed(() => editingLocationId.value !== null);

/** 货位表单里的库区下拉：先按仓库过滤，避免跨仓选错 */
const zonesOfWarehouse = computed(() =>
  locationForm.warehouseId
    ? zones.value.filter((item) => item.warehouseId === locationForm.warehouseId)
    : []
);

const filteredLocations = computed(() =>
  locationZoneFilter.value === ''
    ? locations.value
    : locations.value.filter((item) => item.zoneId === locationZoneFilter.value)
);

/** 货位列表里显示所属仓库，需要从库区反查 */
function warehouseOfZone(zoneId: number): string {
  const zone = zoneById.value.get(zoneId);
  return zone ? warehouseLabel(zone.warehouseId) : '—';
}

function onLocationWarehouseChange(): void {
  // 换仓库必须清空库区：留着上一个仓库的库区，保存时会被后端按"库区不存在"拒绝，
  // 或者更糟 —— 建到另一个仓的库区下面
  locationForm.zoneId = undefined;
}

function openLocationCreate(): void {
  editingLocationId.value = null;
  locationForm.locationCode = '';
  locationForm.warehouseId = physicalWarehouses.value[0]?.id;
  locationForm.zoneId = undefined;
  locationForm.maxCapacity = 0;
  locationForm.isMixAllowed = true;
  locationForm.pickSequence = 0;
  locationErrors.value = {};
  locationDialog.value = true;
}

function openLocationEdit(row: LocationDto): void {
  const zone = zoneById.value.get(row.zoneId);

  editingLocationId.value = row.id;
  locationForm.locationCode = row.locationCode;
  locationForm.warehouseId = zone?.warehouseId;
  locationForm.zoneId = row.zoneId;
  locationForm.maxCapacity = row.maxCapacity;
  locationForm.isMixAllowed = row.isMixAllowed;
  locationForm.pickSequence = row.pickSequence;
  locationErrors.value = {};
  locationDialog.value = true;
}

async function submitLocation(): Promise<void> {
  locationErrors.value = {};

  if (!isEditLocation.value && !locationForm.locationCode.trim()) {
    ElMessage.warning('货位编码不能为空');
    return;
  }

  if (!locationForm.zoneId) {
    ElMessage.warning('请选择所属库区');
    return;
  }

  locationSubmitting.value = true;
  try {
    if (isEditLocation.value) {
      // 编码与所属库区不可改：移动货位等于把库存搬走，属于移库业务而不是主数据维护
      await updateLocation(editingLocationId.value!, {
        maxCapacity: locationForm.maxCapacity,
        isMixAllowed: locationForm.isMixAllowed,
        pickSequence: locationForm.pickSequence
      });
      ElMessage.success('已保存');
    } else {
      await createLocation({
        locationCode: locationForm.locationCode,
        zoneId: locationForm.zoneId,
        maxCapacity: locationForm.maxCapacity,
        isMixAllowed: locationForm.isMixAllowed,
        pickSequence: locationForm.pickSequence
      });
      ElMessage.success('货位已创建');
    }

    locationDialog.value = false;
    await refreshLocations();
  } catch (error) {
    locationErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '保存失败'));
  } finally {
    locationSubmitting.value = false;
  }
}

async function toggleLocation(row: LocationDto): Promise<void> {
  const next = !row.isActive;

  try {
    await ElMessageBox.confirm(
      next ? `确认启用货位「${row.locationCode}」？` : `停用后该货位不能再收发货。确认停用「${row.locationCode}」？`,
      next ? '启用货位' : '停用货位',
      { type: 'warning', confirmButtonText: next ? '确认启用' : '确认停用', cancelButtonText: '取消' }
    );
  } catch {
    return;
  }

  busyId.value = row.id;
  try {
    await setLocationActive(row.id, next);
    ElMessage.success(next ? '已启用' : '已停用');
    await refreshLocations();
  } catch (error) {
    ElMessage.error(extractMessage(error, '操作失败'));
  } finally {
    busyId.value = null;
  }
}

onMounted(loadAll);
</script>

<template>
  <div class="wms-page" v-loading="loading">
    <div class="wms-page__header">
      <h2 class="wms-page__title">仓库与库区</h2>
      <span class="wms-page__meta">仓库 → 库区 → 货位，三层自上而下归属</span>
    </div>

    <div class="wms-panel">
      <el-tabs v-model="activeTab">
        <!-- ── 仓库 ────────────────────────────────── -->
        <el-tab-pane label="仓库" name="warehouse">
          <div class="wms-filter">
            <span class="wms-page__meta">共 {{ warehouses.length }} 个仓库</span>
            <el-button type="primary" class="wms-filter__right" @click="openWarehouseCreate">新建仓库</el-button>
          </div>

          <el-table :data="warehouses" class="wms-table" border>
            <el-table-column prop="warehouseCode" label="编码" width="160" />
            <el-table-column prop="warehouseName" label="名称" min-width="220" />
            <el-table-column label="类型" width="150" align="center">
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
                <el-button link type="primary" @click="openWarehouseEdit(row)">编辑</el-button>
                <el-button
                  link
                  :type="row.isActive ? 'danger' : 'success'"
                  :loading="busyId === row.id"
                  @click="toggleWarehouse(row)"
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
        </el-tab-pane>

        <!-- ── 库区 ────────────────────────────────── -->
        <el-tab-pane label="库区" name="zone">
          <div class="wms-filter">
            <el-select v-model="zoneFilter" placeholder="全部仓库" clearable style="width: 200px">
              <el-option
                v-for="wh in physicalWarehouses"
                :key="wh.id"
                :label="wh.warehouseCode"
                :value="wh.id"
              />
            </el-select>
            <el-button type="primary" @click="openZoneCreate">新建库区</el-button>
            <span class="wms-page__meta">共 {{ filteredZones.length }} 个库区</span>
          </div>

          <el-table :data="filteredZones" class="wms-table" border>
            <el-table-column prop="zoneCode" label="编码" width="150" />
            <el-table-column prop="zoneName" label="名称" min-width="180" />
            <el-table-column label="类型" width="120" align="center">
              <template #default="{ row }">
                <el-tag :type="row.zoneType === 1 || row.zoneType === 6 ? 'warning' : 'info'" size="small" effect="plain">
                  {{ ZONE_TYPE_LABEL[row.zoneType] ?? row.zoneType }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column label="所属仓库" width="140">
              <template #default="{ row }">{{ warehouseLabel(row.warehouseId) }}</template>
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
                <el-button link type="primary" @click="openZoneEdit(row)">编辑</el-button>
                <el-button
                  link
                  :type="row.isActive ? 'danger' : 'success'"
                  :loading="busyId === row.id"
                  @click="toggleZone(row)"
                >{{ row.isActive ? '停用' : '启用' }}</el-button>
              </template>
            </el-table-column>

            <template #empty>
              <div class="wms-empty">该仓库下还没有库区</div>
            </template>
          </el-table>

          <div class="wms-tip">
            库区类型决定系统行为：收货区是收货暂存位的来源，在途区是发货落点，两者缺失会直接导致对应环节不可用。
          </div>
        </el-tab-pane>

        <!-- ── 货位 ────────────────────────────────── -->
        <el-tab-pane label="货位" name="location">
          <div class="wms-filter">
            <el-select v-model="locationZoneFilter" placeholder="全部库区" clearable style="width: 240px">
              <el-option
                v-for="zone in zones.filter((item) => physicalWarehouses.some((wh) => wh.id === item.warehouseId))"
                :key="zone.id"
                :label="zoneOptionLabel(zone)"
                :value="zone.id"
              />
            </el-select>
            <el-button type="primary" @click="openLocationCreate">新建货位</el-button>
            <span class="wms-page__meta">共 {{ filteredLocations.length }} 个货位</span>
          </div>

          <el-table :data="filteredLocations" class="wms-table" border>
            <el-table-column prop="locationCode" label="编码" width="180" />
            <el-table-column label="所属仓库" width="140">
              <template #default="{ row }">{{ warehouseOfZone(row.zoneId) }}</template>
            </el-table-column>
            <el-table-column label="所属库区" width="150">
              <template #default="{ row }">{{ zoneLabel(row.zoneId) }}</template>
            </el-table-column>
            <el-table-column label="容量上限" width="130" align="right">
              <template #default="{ row }">
                <span class="wms-num">{{ row.maxCapacity === 0 ? '不限' : row.maxCapacity.toFixed(4) }}</span>
              </template>
            </el-table-column>
            <el-table-column label="混放" width="90" align="center">
              <template #default="{ row }">{{ row.isMixAllowed ? '允许' : '禁止' }}</template>
            </el-table-column>
            <el-table-column prop="pickSequence" label="拣货顺序" width="110" align="center" />
            <el-table-column label="状态" width="100" align="center">
              <template #default="{ row }">
                <el-tag :type="row.isActive ? 'success' : 'info'" size="small">
                  {{ row.isActive ? '启用' : '停用' }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column label="操作" width="150" align="center" fixed="right">
              <template #default="{ row }">
                <el-button link type="primary" @click="openLocationEdit(row)">编辑</el-button>
                <el-button
                  link
                  :type="row.isActive ? 'danger' : 'success'"
                  :loading="busyId === row.id"
                  @click="toggleLocation(row)"
                >{{ row.isActive ? '停用' : '启用' }}</el-button>
              </template>
            </el-table-column>

            <template #empty>
              <div class="wms-empty">该库区下还没有货位</div>
            </template>
          </el-table>

          <div class="wms-tip">
            拣货顺序越小越先拣（0 表示未设置）。收货暂存位取收货区里拣货顺序最小的那个货位。
          </div>
        </el-tab-pane>
      </el-tabs>
    </div>

    <!-- 仓库表单 -->
    <el-dialog
      v-model="warehouseDialog"
      :title="isEditWarehouse ? '编辑仓库' : '新建仓库'"
      width="480px"
    >
      <el-form label-width="88px">
        <el-form-item label="仓库编码" :required="!isEditWarehouse">
          <el-input v-model="warehouseForm.warehouseCode" :disabled="isEditWarehouse" placeholder="如 WH-02，最多 16 字" />
        </el-form-item>
        <div v-for="msg in warehouseErrors.warehouseCode ?? warehouseErrors.WarehouseCode ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="仓库名称">
          <el-input v-model="warehouseForm.warehouseName" placeholder="如 二号成品仓，最多 64 字" />
        </el-form-item>
        <div v-for="msg in warehouseErrors.warehouseName ?? warehouseErrors.WarehouseName ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <div class="wms-tip wms-tip--form">
          这里创建的始终是实体仓。在途仓不参与货位管理、报表必须排除，
          勾错会让总库存把在途算两遍，所以不开放此选项。
        </div>
      </el-form>

      <template #footer>
        <el-button @click="warehouseDialog = false">取消</el-button>
        <el-button type="primary" :loading="warehouseSubmitting" @click="submitWarehouse">保存</el-button>
      </template>
    </el-dialog>

    <!-- 库区表单 -->
    <el-dialog v-model="zoneDialog" :title="isEditZone ? '编辑库区' : '新建库区'" width="520px">
      <el-form label-width="96px">
        <el-form-item label="库区编码" :required="!isEditZone">
          <el-input v-model="zoneForm.zoneCode" :disabled="isEditZone" placeholder="如 Z-A，最多 16 字" />
        </el-form-item>
        <div v-for="msg in zoneErrors.zoneCode ?? zoneErrors.ZoneCode ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="库区名称">
          <el-input v-model="zoneForm.zoneName" placeholder="如 A 区存储，最多 64 字" />
        </el-form-item>
        <div v-for="msg in zoneErrors.zoneName ?? zoneErrors.ZoneName ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="所属仓库" :required="!isEditZone">
          <el-select v-model="zoneForm.warehouseId" :disabled="isEditZone" style="width: 260px">
            <el-option
              v-for="wh in physicalWarehouses"
              :key="wh.id"
              :label="`${wh.warehouseCode} ${wh.warehouseName}`"
              :value="wh.id"
            />
          </el-select>
        </el-form-item>
        <div v-if="isEditZone" class="wms-tip wms-tip--form">
          所属仓库不可改：改归属等于把已有货位和库存搬到另一座仓，属于移库业务而不是主数据维护。
        </div>

        <el-form-item label="库区类型">
          <el-select v-model="zoneForm.zoneType" style="width: 260px">
            <el-option v-for="type in ZONE_TYPES" :key="type.value" :label="type.label" :value="type.value" />
          </el-select>
        </el-form-item>
        <div class="wms-tip wms-tip--form">{{ currentZoneHint }}</div>
      </el-form>

      <template #footer>
        <el-button @click="zoneDialog = false">取消</el-button>
        <el-button type="primary" :loading="zoneSubmitting" @click="submitZone">保存</el-button>
      </template>
    </el-dialog>

    <!-- 货位表单 -->
    <el-dialog v-model="locationDialog" :title="isEditLocation ? '编辑货位' : '新建货位'" width="520px">
      <el-form label-width="96px">
        <el-form-item label="货位编码" :required="!isEditLocation">
          <el-input v-model="locationForm.locationCode" :disabled="isEditLocation" placeholder="如 A-01-01-01，最多 32 字" />
        </el-form-item>
        <div v-for="msg in locationErrors.locationCode ?? locationErrors.LocationCode ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="所属仓库">
          <el-select
            v-model="locationForm.warehouseId"
            :disabled="isEditLocation"
            style="width: 260px"
            @change="onLocationWarehouseChange"
          >
            <el-option
              v-for="wh in physicalWarehouses"
              :key="wh.id"
              :label="`${wh.warehouseCode} ${wh.warehouseName}`"
              :value="wh.id"
            />
          </el-select>
        </el-form-item>

        <el-form-item label="所属库区" :required="!isEditLocation">
          <el-select
            v-model="locationForm.zoneId"
            :disabled="isEditLocation"
            placeholder="先选仓库，再选库区"
            style="width: 260px"
          >
            <el-option
              v-for="zone in zonesOfWarehouse"
              :key="zone.id"
              :label="`${zone.zoneCode} ${zone.zoneName}`"
              :value="zone.id"
            />
          </el-select>
        </el-form-item>
        <div v-for="msg in locationErrors.zoneId ?? locationErrors.ZoneId ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>
        <div v-if="isEditLocation" class="wms-tip wms-tip--form">
          编码与所属库区不可改：换库区等于把库存搬到另一个位置，应该走移库业务而不是改主数据。
        </div>

        <el-form-item label="容量上限">
          <el-input-number v-model="locationForm.maxCapacity" :min="0" :precision="4" :step="1" />
          <span class="wms-inline-tip">0 表示不限</span>
        </el-form-item>

        <el-form-item label="允许混放">
          <el-switch v-model="locationForm.isMixAllowed" />
          <span class="wms-inline-tip">关闭后该货位只能放同一物料同一批次</span>
        </el-form-item>

        <el-form-item label="拣货顺序">
          <el-input-number v-model="locationForm.pickSequence" :min="0" :step="1" />
          <span class="wms-inline-tip">越小越先拣；收货暂存位取收货区里最小者</span>
        </el-form-item>
      </el-form>

      <template #footer>
        <el-button @click="locationDialog = false">取消</el-button>
        <el-button type="primary" :loading="locationSubmitting" @click="submitLocation">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.wms-page__meta {
  color: var(--wms-text-muted);
  font-size: 12px;
}

.wms-filter__right {
  margin-left: auto;
}

.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  margin-top: var(--wms-space-2);
}

.wms-tip--form {
  padding-left: 96px;
  margin-bottom: var(--wms-space-2);
}

.wms-inline-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  margin-left: var(--wms-space-2);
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
