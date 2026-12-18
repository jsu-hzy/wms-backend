/**
 * 数量展示。
 *
 * 库里的数量是 decimal(18,4)，直接 toFixed(4) 会在界面上出现 1316.0000、3.0000
 * 这种「一位有效数字带四个零」的冗余；全丢掉小数又会让 0.5 变成 1。
 * 这里保留最多 4 位，再把多余的尾零去掉：1316、37.5、3。
 */
export function formatQty(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) {
    return '—';
  }

  return value
    .toFixed(4)
    .replace(/\.?0+$/, '');
}

/** 容量为 0 表示「不限」，不能显示成 0。 */
export function formatCapacity(value: number | null | undefined): string {
  if (!value) {
    return '不限';
  }

  return formatQty(value);
}
