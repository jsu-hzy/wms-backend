using System.Security.Claims;
using Wms.Application.Identity;
using Wms.Contracts.Identity;

namespace Wms.Api.Endpoints;

/// <summary>
/// 认证端点。登录本身必须匿名可访问，其余接口都要求登录。
/// </summary>
public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("认证");

        group.MapPost("/login", async (
                LoginRequest request,
                IAuthService authService,
                CancellationToken cancellationToken) =>
            {
                // 业务异常（用户名/密码错误、账号锁定）由全局中间件转成 422，
                // 这里不做 try-catch —— 端点里写业务判断是明令禁止的
                var result = await authService.LoginAsync(request, cancellationToken);
                return Results.Ok(result);
            })
            .AllowAnonymous()
            .WithSummary("登录并返回 JWT");

        group.MapGet("/me", async (
                ClaimsPrincipal principal,
                IAuthService authService,
                CancellationToken cancellationToken) =>
            {
                var userName = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                               ?? principal.FindFirstValue("sub");

                if (string.IsNullOrWhiteSpace(userName))
                {
                    return Results.Unauthorized();
                }

                var current = await authService.GetCurrentAsync(userName, cancellationToken);

                // 令牌有效但用户已被删除/停用：返回 401 而不是空对象，
                // 前端据此直接踢回登录页
                return current is null ? Results.Unauthorized() : Results.Ok(current);
            })
            .RequireAuthorization()
            .WithSummary("当前登录人与权限点");

        return app;
    }
}
