<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { listPartners, createPartner, updatePartner } from '@/api/masterData';
import { extractFieldErrors, extractMessage } from '@/api/http';
import { PARTNER_TYPE_LABEL, type PartnerDto } from '@/api/types';

const rows = ref<PartnerDto[]>([]);
const loading = ref(false);
const typeFilter = ref<number | ''>('');

const dialogVisible = ref(false);
const submitting = ref(false);
const editingId = ref<number | null>(null);
const fieldErrors = ref<Record<string, string[]>>({});

const form = reactive({
  partnerCode: '',
  partnerName: '',
  partnerType: 1,
  contactPerson: '',
  contactPhone: '',
  address: ''
});

const isEdit = computed(() => editingId.value !== null);
const title = computed(() => (isEdit.value ? '编辑往来单位' : '新建往来单位'));

async function load(): Promise<void> {
  loading.value = true;
  try {
    const type = typeFilter.value === '' ? undefined : typeFilter.value;
    rows.value = await listPartners(type);
  } catch (error) {
    ElMessage.error(extractMessage(error, '加载往来单位失败'));
  } finally {
    loading.value = false;
  }
}

function openCreate(): void {
  editingId.value = null;
  form.partnerCode = '';
  form.partnerName = '';
  form.partnerType = 1;
  form.contactPerson = '';
  form.contactPhone = '';
  form.address = '';
  fieldErrors.value = {};
  dialogVisible.value = true;
}

function openEdit(row: PartnerDto): void {
  editingId.value = row.id;
  form.partnerCode = row.partnerCode;
  form.partnerName = row.partnerName;
  form.partnerType = row.partnerType;
  form.contactPerson = row.contactPerson ?? '';
  form.contactPhone = row.contactPhone ?? '';
  // 列表 DTO 不含地址，编辑时无法回显；留空表示不改（后端按传入值覆盖）
  form.address = '';
  fieldErrors.value = {};
  dialogVisible.value = true;
}

async function submit(): Promise<void> {
  fieldErrors.value = {};

  if (!form.partnerName.trim()) {
    ElMessage.warning('往来单位名称不能为空');
    return;
  }

  if (!isEdit.value && !form.partnerCode.trim()) {
    ElMessage.warning('往来单位编码不能为空');
    return;
  }

  submitting.value = true;
  try {
    if (isEdit.value) {
      await updatePartner(editingId.value!, {
        partnerName: form.partnerName,
        partnerType: form.partnerType,
        contactPerson: form.contactPerson || null,
        contactPhone: form.contactPhone || null,
        address: form.address || null
      });
      ElMessage.success('已保存');
    } else {
      await createPartner({
        partnerCode: form.partnerCode,
        partnerName: form.partnerName,
        partnerType: form.partnerType,
        contactPerson: form.contactPerson || null,
        contactPhone: form.contactPhone || null,
        address: form.address || null
      });
      ElMessage.success('往来单位已创建');
    }

    dialogVisible.value = false;
    await load();
  } catch (error) {
    // 422 的字段级 errors 直接挂到对应输入框下方，不弹全局 toast 了事
    fieldErrors.value = extractFieldErrors(error);
    ElMessage.error(extractMessage(error, '保存失败'));
  } finally {
    submitting.value = false;
  }
}

function reset(): void {
  typeFilter.value = '';
  void load();
}

onMounted(load);
</script>

<template>
  <div class="wms-page">
    <div class="wms-page__header">
      <h2 class="wms-page__title">往来单位</h2>
      <div class="wms-actions">
        <span class="wms-page__meta">共 {{ rows.length }} 条</span>
        <el-button type="primary" @click="openCreate">新建往来单位</el-button>
      </div>
    </div>

    <div class="wms-panel">
      <div class="wms-filter">
        <el-select v-model="typeFilter" placeholder="角色" clearable style="width: 160px">
          <el-option label="供应商" :value="1" />
          <el-option label="客户" :value="2" />
        </el-select>
        <el-button type="primary" @click="load">查询</el-button>
        <el-button @click="reset">重置</el-button>
        <span class="wms-tip">查供应商/客户时会自动包含「两者都是」的单位</span>
      </div>

      <el-table v-loading="loading" :data="rows" class="wms-table" border>
        <el-table-column prop="partnerCode" label="编码" width="150" />
        <el-table-column prop="partnerName" label="名称" min-width="220" show-overflow-tooltip />
        <el-table-column label="角色" width="150" align="center">
          <template #default="{ row }">
            <el-tag type="info" size="small" effect="plain">
              {{ PARTNER_TYPE_LABEL[row.partnerType] ?? row.partnerType }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="contactPerson" label="联系人" width="140" />
        <el-table-column prop="contactPhone" label="电话" width="160" />
        <el-table-column label="状态" width="100" align="center">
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
          <div class="wms-empty">没有符合条件的往来单位</div>
        </template>
      </el-table>
    </div>

    <el-dialog v-model="dialogVisible" :title="title" width="520px">
      <el-form label-width="96px">
        <el-form-item label="单位编码" :required="!isEdit">
          <el-input v-model="form.partnerCode" :disabled="isEdit" placeholder="如 SUP-005" />
        </el-form-item>
        <div v-for="msg in fieldErrors.partnerCode ?? fieldErrors.PartnerCode ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="单位名称">
          <el-input v-model="form.partnerName" placeholder="如 长沙钢铁有限公司" />
        </el-form-item>
        <div v-for="msg in fieldErrors.partnerName ?? fieldErrors.PartnerName ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="角色">
          <el-radio-group v-model="form.partnerType">
            <el-radio :value="1">供应商</el-radio>
            <el-radio :value="2">客户</el-radio>
            <el-radio :value="3">两者</el-radio>
          </el-radio-group>
        </el-form-item>
        <div v-for="msg in fieldErrors.partnerType ?? fieldErrors.PartnerType ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="联系人">
          <el-input v-model="form.contactPerson" placeholder="可不填，最多 50 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.contactPerson ?? fieldErrors.ContactPerson ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="联系电话">
          <el-input v-model="form.contactPhone" placeholder="可不填，最多 32 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.contactPhone ?? fieldErrors.ContactPhone ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>

        <el-form-item label="地址">
          <el-input v-model="form.address" type="textarea" :rows="2" placeholder="可不填，最多 200 字" />
        </el-form-item>
        <div v-for="msg in fieldErrors.address ?? fieldErrors.Address ?? []" :key="msg" class="wms-field-error">
          {{ msg }}
        </div>
        <div v-if="isEdit" class="wms-tip">列表接口不返回地址，编辑时留空表示按空值保存</div>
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

/* 提示文案是业务说明，不是装饰；用次要色而不是图标 */
.wms-tip {
  color: var(--wms-text-muted);
  font-size: 12px;
  display: flex;
  align-items: center;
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
