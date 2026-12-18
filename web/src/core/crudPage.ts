import { ElMessage, ElMessageBox } from 'element-plus';
import { extractFieldErrors, extractMessage } from '@/api/http';
import type { CrudApi, ListQuery } from './crudApi';

/** 列表页的行至少要能定位（id）与判断启停（isActive）。 */
export interface CrudRow {
  id: number;
  isActive?: boolean;
}

/**
 * 主数据列表页的抽象基类。
 *
 * 一个「列表 + 新建/编辑弹窗 + 停用」页面里，真正属于业务的部分只有三件事：
 * 表单长什么样、提交时怎么转换、校验规则是什么；其余都是同一套流程：
 * 加载 → 分页 → 开弹窗 → 提交 → 422 字段错误落到输入框 → 停用确认。
 *
 * 用法（页面里一行）：
 *   const vm = reactive(new MaterialPage());
 * 模板直接绑 vm.rows / vm.openCreate / vm.form，继承来的状态与方法不用重写。
 */
export abstract class CrudPage<
  TRow extends CrudRow,
  TForm extends Record<string, any>,
  TCreate = unknown,
  TUpdate = unknown
> {
  /** 中文实体名，用于弹窗标题、提示语。 */
  protected abstract readonly entityName: string;
  /** 该实体的列表 / 新建 / 修改 / 启停接口。 */
  protected abstract readonly api: CrudApi<TRow, TCreate, TUpdate>;
  /** 表单的初始值（新建时整份复位，编辑时作为基线再覆盖行数据）。 */
  protected abstract emptyForm(): TForm;
  protected abstract toCreate(form: TForm): TCreate;
  protected abstract toUpdate(form: TForm): TUpdate;

  /** 列表数据与加载态。 */
  rows: TRow[] = [];
  loading = false;
  /** 正在执行行内动作（停用/启用）的行 id，用于按钮 loading。 */
  busyId: number | null = null;

  /** 客户端分页：主数据一次拉完，这里切片让表格行为与服务端分页一致。 */
  page = 1;
  pageSize = 20;

  /** 弹窗状态。form 初始为空对象，openCreate/openEdit 时整份赋值 —— */
  /** 不在字段初始化里调 emptyForm()，否则子类字段还没初始化就被读，会拿到 undefined。 */
  dialogVisible = false;
  submitting = false;
  editingId: number | null = null;
  fieldErrors: Record<string, string[]> = {};
  form = {} as TForm;

  /** 新建/启动开关等场景的默认提示语，子类可覆盖。 */
  protected get createdMessage(): string {
    return `${this.entityName}已创建`;
  }

  get total(): number {
    return this.rows.length;
  }

  get pagedRows(): TRow[] {
    const start = (this.page - 1) * this.pageSize;
    return this.rows.slice(start, start + this.pageSize);
  }

  get isEdit(): boolean {
    return this.editingId !== null;
  }

  get dialogTitle(): string {
    return `${this.isEdit ? '编辑' : '新建'}${this.entityName}`;
  }

  /** 列表查询条件，子类把筛选框的值映射成接口参数。 */
  protected listParams(): ListQuery {
    return {};
  }

  /** 提交前校验，返回提示语表示拦截。 */
  protected validate(_form: TForm): string | null {
    return null;
  }

  /** 行数据 → 表单（列表 DTO 缺字段的，在这里决定留空还是回填）。 */
  protected fromRow(row: TRow): Partial<TForm> {
    return row as unknown as Partial<TForm>;
  }

  /** 提交成功后的钩子（例如刷新关联下拉）。 */
  protected async afterSubmit(): Promise<void> {}

  /** 行在确认框里的显示名，默认用名称字段。 */
  protected rowLabel(row: TRow): string {
    const value = (row as unknown as Record<string, unknown>).partnerName
      ?? (row as unknown as Record<string, unknown>).warehouseName
      ?? (row as unknown as Record<string, unknown>).employeeName
      ?? (row as unknown as Record<string, unknown>).materialName
      ?? (row as unknown as Record<string, unknown>).zoneName
      ?? (row as unknown as Record<string, unknown>).locationCode
      ?? row.id;
    return String(value);
  }

  /** 停用前的业务后果说明，默认一句通用提示。 */
  protected stopHint(row: TRow): string {
    return `停用后该${this.entityName}不能再被新单据选用，历史记录不受影响。确认停用「${this.rowLabel(row)}」？`;
  }

  async load(): Promise<void> {
    this.loading = true;
    try {
      this.rows = await this.api.list(this.listParams());
      this.page = 1;
    } catch (error) {
      ElMessage.error(extractMessage(error, `加载${this.entityName}失败`));
    } finally {
      this.loading = false;
    }
  }

  openCreate(): void {
    this.editingId = null;
    this.form = this.emptyForm();
    this.fieldErrors = {};
    this.dialogVisible = true;
  }

  openEdit(row: TRow): void {
    this.editingId = row.id;
    this.form = { ...this.emptyForm(), ...this.fromRow(row) };
    this.fieldErrors = {};
    this.dialogVisible = true;
  }

  async submit(): Promise<void> {
    const message = this.validate(this.form);
    if (message) {
      ElMessage.warning(message);
      return;
    }

    this.fieldErrors = {};
    this.submitting = true;
    try {
      if (this.editingId !== null) {
        await this.api.update(this.editingId, this.toUpdate(this.form));
        ElMessage.success('已保存');
      } else {
        await this.api.create(this.toCreate(this.form));
        ElMessage.success(this.createdMessage);
      }

      this.dialogVisible = false;
      await this.load();
      await this.afterSubmit();
    } catch (error) {
      // 422 的字段级错误挂到对应输入框下方，别用一个全局 toast 糊过去
      this.fieldErrors = extractFieldErrors(error);
      ElMessage.error(extractMessage(error, '保存失败'));
    } finally {
      this.submitting = false;
    }
  }

  async toggleActive(row: TRow): Promise<void> {
    const next = !row.isActive;

    try {
      await ElMessageBox.confirm(
        next ? `确认启用${this.entityName}「${this.rowLabel(row)}」？` : this.stopHint(row),
        `${next ? '启用' : '停用'}${this.entityName}`,
        { type: 'warning', confirmButtonText: next ? '确认启用' : '确认停用', cancelButtonText: '取消' }
      );
    } catch {
      return;
    }

    this.busyId = row.id;
    try {
      await this.api.setActive(row.id, next);
      ElMessage.success(next ? '已启用' : '已停用');
      await this.load();
    } catch (error) {
      ElMessage.error(extractMessage(error, '操作失败'));
    } finally {
      this.busyId = null;
    }
  }

  /** 重置筛选后重新加载，子类覆盖 resetFilters 清自己的筛选框。 */
  reset(): void {
    this.resetFilters();
    void this.load();
  }

  protected resetFilters(): void {}
}
