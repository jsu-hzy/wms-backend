using FluentValidation;
using Wms.Application.Common;

namespace Wms.Infrastructure.Persistence.MasterData.Commands;

/// <summary>
/// 校验器的统一调用入口：把 FluentValidation 的结果翻译成 Application 自己的异常。
///
/// 为什么抽出来：每个写用例都要做同一件事（跑校验、按字段分组、抛异常）。
/// 抄五遍的话，某天有人只改了其中一处（比如改成取第一个错误），
/// 前端就会发现"有的接口返回全部错误、有的只返回一条"，很难排查。
/// </summary>
internal static class CommandValidation
{
    public static async Task EnsureValidAsync<T>(
        IValidator<T> validator,
        T request,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request, cancellationToken);

        if (result.IsValid)
        {
            return;
        }

        // 按属性名分组：前端拿到的 errors 可以直接对应到输入框
        var errors = result.Errors
            .GroupBy(failure => failure.PropertyName)
            .ToDictionary(
                group => group.Key,
                group => group.Select(failure => failure.ErrorMessage).ToArray());

        throw new ValidationFailedException(errors);
    }
}
