import http from '@/api/http';

/** 列表接口的查询参数（键值都透传给后端，未定义的会被 axios 丢掉）。 */
export type ListQuery = Record<string, unknown>;

/**
 * 「查列表 / 新建 / 修改 / 停用」这一套动作的抽象基类。
 *
 * 后端所有主数据资源的 CRUD 形状是同一个模子：
 *   GET    {resource}            列表（主数据量小，一次拉完）
 *   POST   {resource}            新建，201 + { id }
 *   PUT    {resource}/{id}       修改，204
 *   PATCH  {resource}/{id}/active 停用/启用，204
 *
 * 子类只需要声明 resource 与三个 DTO 类型，不再各写一遍
 * 「发请求 → 取 data → 返回」这三行样板代码。
 */
export abstract class CrudApi<TList, TCreate = unknown, TUpdate = unknown> {
  /** 资源路径，如 '/master-data/materials'。 */
  protected abstract readonly resource: string;

  /** 是否附带 take=500。单据类接口自身有分页参数，子类可置为 undefined。 */
  protected readonly defaultTake: number | undefined = 500;

  async list(params: ListQuery = {}): Promise<TList[]> {
    const query = this.defaultTake === undefined ? params : { take: this.defaultTake, ...params };
    const { data } = await http.get<TList[]>(this.resource, { params: query });
    return data;
  }

  async create(payload: TCreate): Promise<number> {
    const { data } = await http.post<{ id: number }>(this.resource, payload);
    return data.id;
  }

  async update(id: number, payload: TUpdate): Promise<void> {
    await http.put(`${this.resource}/${id}`, payload);
  }

  /** 主数据只停用不删除：历史单据还引用着这些行，硬删会让旧单据查不出名字。 */
  async setActive(id: number, active: boolean): Promise<void> {
    await http.patch(`${this.resource}/${id}/active`, null, { params: { active } });
  }
}
