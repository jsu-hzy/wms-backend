<script setup lang="ts">
import { computed } from 'vue';

export interface FieldOption {
  label: string;
  value: string | number;
}

export interface FormField {
  key: string;
  label: string;
  type?: 'text' | 'number' | 'textarea' | 'switch' | 'select' | 'radio' | 'date';
  placeholder?: string;
  /** 新建时标红星；编辑态一般由 lockOnEdit 接管。 */
  required?: boolean;
  /** 编辑时禁用（编码、工号、所属仓库这类不可改字段）。 */
  lockOnEdit?: boolean;
  options?: FieldOption[];
  min?: number;
  precision?: number;
  step?: number;
  rows?: number;
  /** 字段下方的说明，随表单值变化时给函数。 */
  hint?: (form: Record<string, any>) => string;
  /** 值变化后的联动（例如换仓库时清空已选库区）。 */
  onChange?: (form: Record<string, any>) => void;
}

/**
 * 声明式表单弹窗：字段由数据描述，页面只负责「表单值 + 校验 + 提交」。
 * 字段级 422 错误直接落到对应输入框下方，不需要每个页面再写一遍 v-for。
 */
const visible = defineModel<boolean>({ required: true });

const props = withDefaults(
  defineProps<{
    title: string;
    fields: FormField[];
    form: Record<string, any>;
    errors?: Record<string, string[]>;
    submitting?: boolean;
    isEdit?: boolean;
    width?: string;
    labelWidth?: string;
    saveText?: string;
    /** 表单底部的整体说明（如「建计划会按当前账面打快照」）。 */
    tip?: string;
  }>(),
  {
    errors: () => ({}),
    submitting: false,
    isEdit: false,
    width: '520px',
    labelWidth: '96px',
    saveText: '保存',
    tip: ''
  }
);

const emit = defineEmits<{ submit: [] }>();

/** 后端 422 的键是 PascalCase，前端字段是 camelCase，两边都要认。 */
function errorOf(key: string): string[] {
  const pascal = key.charAt(0).toUpperCase() + key.slice(1);
  return props.errors[key] ?? props.errors[pascal] ?? [];
}

const resolveHint = (field: FormField): string => {
  return field.hint ? field.hint(props.form) : '';
};

const hasTip = computed(() => Boolean(props.tip));
</script>

<template>
  <el-dialog v-model="visible" :title="props.title" :width="props.width">
    <el-form :label-width="props.labelWidth">
      <template v-for="field in props.fields" :key="field.key">
        <el-form-item :label="field.label" :required="field.required && !props.isEdit">
          <el-select
            v-if="field.type === 'select'"
            v-model="props.form[field.key]"
            :placeholder="field.placeholder"
            :disabled="field.lockOnEdit && props.isEdit"
            style="width: 100%"
            @change="field.onChange?.(props.form)"
          >
            <el-option
              v-for="option in field.options ?? []"
              :key="option.value"
              :label="option.label"
              :value="option.value"
            />
          </el-select>

          <el-radio-group
            v-else-if="field.type === 'radio'"
            v-model="props.form[field.key]"
            :disabled="field.lockOnEdit && props.isEdit"
          >
            <el-radio v-for="option in field.options ?? []" :key="option.value" :value="option.value">
              {{ option.label }}
            </el-radio>
          </el-radio-group>

          <el-input-number
            v-else-if="field.type === 'number'"
            v-model="props.form[field.key]"
            :min="field.min"
            :precision="field.precision"
            :step="field.step"
            :disabled="field.lockOnEdit && props.isEdit"
          />

          <el-switch
            v-else-if="field.type === 'switch'"
            v-model="props.form[field.key]"
            :disabled="field.lockOnEdit && props.isEdit"
          />

          <el-input
            v-else-if="field.type === 'textarea'"
            v-model="props.form[field.key]"
            type="textarea"
            :rows="field.rows ?? 2"
            :placeholder="field.placeholder"
            :disabled="field.lockOnEdit && props.isEdit"
          />

          <el-date-picker
            v-else-if="field.type === 'date'"
            v-model="props.form[field.key]"
            type="date"
            value-format="YYYY-MM-DD"
            :disabled="field.lockOnEdit && props.isEdit"
          />

          <el-input
            v-else
            v-model="props.form[field.key]"
            :placeholder="field.placeholder"
            :disabled="field.lockOnEdit && props.isEdit"
          />
        </el-form-item>

        <div v-for="msg in errorOf(field.key)" :key="msg" class="wms-field-error">{{ msg }}</div>
        <div v-if="resolveHint(field)" class="wms-tip wms-tip--form">{{ resolveHint(field) }}</div>
      </template>

      <div v-if="hasTip" class="wms-tip">{{ props.tip }}</div>
    </el-form>

    <template #footer>
      <el-button @click="visible = false">取消</el-button>
      <el-button type="primary" :loading="props.submitting" @click="emit('submit')">
        {{ props.saveText }}
      </el-button>
    </template>
  </el-dialog>
</template>
