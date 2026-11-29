namespace Wms.Contracts.Common;

/// <summary>
/// 统一分页响应：items + 当前页 + 每页条数 + 总条数。
/// 前端靠 total 才能画页码，光返回一页数组无法知道还有多少。
/// </summary>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int Total);
