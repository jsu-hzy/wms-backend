<script setup lang="ts">
import type { Column, TagSpec } from '@/core/table';

/**
 * 声明式表格：列由数据描述，页面里不再逐个手写 el-table-column。
 * 自定义动作列用 slot 声明，模板里同名插槽接住即可。
 */
const props = withDefaults(
  defineProps<{
    columns: Column<any>[];
    rows: any[];
    loading?: boolean;
    emptyText?: string;
  }>(),
  { loading: false, emptyText: '没有符合条件的数据' }
);

function asTags(spec: TagSpec | TagSpec[] | null): TagSpec[] {
  if (!spec) {
    return [];
  }

  return Array.isArray(spec) ? spec : [spec];
}
</script>

<template>
  <el-table v-loading="props.loading" :data="props.rows" class="wms-table" border>
    <el-table-column
      v-for="col in props.columns"
      :key="col.key"
      :prop="col.prop"
      :label="col.label"
      :width="col.width"
      :min-width="col.minWidth"
      :align="col.align ?? 'left'"
      :fixed="col.fixed"
      :show-overflow-tooltip="col.tooltip"
    >
      <template v-if="col.slot" #default="{ row }">
        <slot :name="col.slot" :row="row" />
      </template>
      <template v-else-if="col.tag" #default="{ row }">
        <el-tag
          v-for="(item, index) in asTags(col.tag(row))"
          :key="index"
          :type="item.type ?? 'info'"
          :effect="item.plain ? 'plain' : 'light'"
          size="small"
        >{{ item.text }}</el-tag>
      </template>
      <template v-else-if="col.num" #default="{ row }">
        <span class="wms-num" :class="col.className?.(row)">{{ col.num(row) }}</span>
      </template>
      <template v-else-if="col.text" #default="{ row }">
        <span :class="col.className?.(row)">{{ col.text(row) }}</span>
      </template>
    </el-table-column>

    <template #empty>
      <div class="wms-empty">{{ props.emptyText }}</div>
    </template>
  </el-table>
</template>
