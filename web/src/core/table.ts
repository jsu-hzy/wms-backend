/** 单元格里的标签描述。 */
export interface TagSpec {
  text: string;
  type?: 'primary' | 'success' | 'info' | 'warning' | 'danger';
  plain?: boolean;
}

/**
 * 表格列声明。
 *
 * 一张列表页的「列」本质上就是数据，不该用十几行 el-table-column 模板表达。
 * 四种渲染方式覆盖现有全部页面：
 *   prop  → 原样取值
 *   text  → 计算文本（空值显示 — 之类）
 *   tag   → 状态标签（可一次返回多个）
 *   num   → 数字列，右对齐等宽
 *   slot  → 页面自带插槽（操作列、多标签等特殊情况）
 */
export interface Column<TRow = Record<string, any>> {
  key: string;
  label: string;
  width?: number | string;
  minWidth?: number | string;
  align?: 'left' | 'center' | 'right';
  fixed?: 'left' | 'right';
  /** 内容超长时省略并显示 tooltip（长名称列必开）。 */
  tooltip?: boolean;
  prop?: string;
  text?: (row: TRow) => string;
  /** 给单元格附加类名（例如差异行标红）。 */
  className?: (row: TRow) => string;
  tag?: (row: TRow) => TagSpec | TagSpec[] | null;
  num?: (row: TRow) => string;
  slot?: string;
}
