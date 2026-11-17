namespace Wms.Application.Common;

/// <summary>
/// 入参校验失败。
///
/// 为什么不直接抛 FluentValidation 的 <c>ValidationException</c>？
/// 那会让 Api 层被迫引用 FluentValidation —— 校验库换了（或者某个接口改用手写校验），
/// 端点就得跟着改。用自己定义的异常，Api 只认"校验失败"这件事，
/// 不关心是谁、用什么库判定的。
///
/// 为什么和 DomainException 分开？
/// 两者都是 422，但语义不同：这个表示"请求格式/取值不合法"，可以精确到字段；
/// DomainException 表示"格式没问题，但业务规则不允许"。前端处理方式不同：
/// 前者应把错误显示在对应输入框旁边，后者应整体提示。
/// </summary>
public sealed class ValidationFailedException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("请求参数校验失败。")
{
    /// <summary>字段名 → 错误信息列表。字段名用请求 DTO 的属性名，前端可直接对应到输入框。</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
