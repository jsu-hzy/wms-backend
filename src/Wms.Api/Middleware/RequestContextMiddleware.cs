using System.Text.RegularExpressions;

namespace Wms.Api.Middleware;

/// <summary>
/// 请求上下文中间件：为每次请求确定一个 TraceId，并放进日志作用域。
///
/// 为什么必须放在 UseExceptionHandler 之前？
/// 异常处理器是在管道更外层兜底的；如果它在 TraceId 作用域之外，
/// 它打出的错误日志就没有 TraceId，最需要定位的那一类日志反而串不起来。
/// </summary>
public sealed class RequestContextMiddleware(
    RequestDelegate next,
    ILogger<RequestContextMiddleware> logger)
{
    private static readonly Regex TraceIdPattern = new(
        "^[0-9a-fA-F-]{16,64}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers["X-Trace-Id"].ToString().Trim();

        var traceId = TraceIdPattern.IsMatch(incoming)
            ? incoming
            : Guid.NewGuid().ToString("N");

        context.TraceIdentifier = traceId;

        // 必须在响应开始前注册：响应一旦开始，再写头会抛异常
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Trace-Id"] = traceId;
            return Task.CompletedTask;
        });

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["TraceId"] = traceId,
            ["Path"] = context.Request.Path.Value ?? "-"
        });

        await next(context);
    }
}
