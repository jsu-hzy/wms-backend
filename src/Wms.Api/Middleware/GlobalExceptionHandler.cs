using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Wms.Application.Common;
using Wms.Domain.Common;

namespace Wms.Api.Middleware;

/// <summary>
/// 全局异常处理：把「业务规则不允许」和「程序出错」分开对待。
///
/// 为什么要分开：
/// - <see cref="DomainException"/> 是用户操作触发的（扫错标签、库存不足），
///   属于预期内，返回 422 并附上人能看懂的原因，日志记 Information 就够；
/// - 其它异常（空引用、数据库连不上）是程序问题，返回 500 且<b>不把堆栈暴露给前端</b>，
///   日志记 Error 并触发告警。
///
/// 如果两者混在一起，会同时造成两个问题：
/// 真正的事故被大量业务校验失败淹没；或者把内部堆栈泄漏给调用方。
/// </summary>
public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // 入参校验失败：422 + 字段级错误，前端可以直接把每条错误挂到对应输入框
        if (exception is ValidationFailedException validationFailed)
        {
            logger.LogInformation(
                "入参校验失败：{Path} - {Fields}",
                httpContext.Request.Path,
                string.Join(", ", validationFailed.Errors.Keys));

            httpContext.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;

            return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                Exception = exception,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status422UnprocessableEntity,
                    Title = "请求参数不合法",
                    Detail = validationFailed.Message,
                    Type = "https://httpstatuses.io/422",
                    // 字段级明细放在扩展字段里，前端按 propertyName 定位输入框
                    Extensions = { ["errors"] = validationFailed.Errors }
                }
            });
        }

        if (exception is not DomainException domainException)
        {
            // 交给框架默认处理（500）。这里不吞掉，是为了让真正的 bug 保持刺眼。
            return false;
        }

        // 业务拦截不是故障，用 Information 级别，避免污染错误告警
        logger.LogInformation(
            "业务规则拦截：{Path} - {Message}",
            httpContext.Request.Path,
            domainException.Message);

        httpContext.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = "业务规则不允许该操作",
                Detail = domainException.Message,
                Type = "https://httpstatuses.io/422"
            }
        });
    }
}
