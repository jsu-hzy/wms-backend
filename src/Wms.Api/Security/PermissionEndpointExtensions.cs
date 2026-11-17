namespace Wms.Api.Security;

/// <summary>
/// 权限点校验的端点扩展。
///
/// 为什么在端点过滤器里做，而不是写一个全局中间件？
/// 因为权限点与端点是一一对应的：写在端点旁边，改接口时不会忘记改权限判断。
/// 全局中间件要靠 URL 匹配，一旦路由改了，权限判断会静默失效 ——
/// 而"静默失效"在权限上等于没有权限。
///
/// 返回 403 而不是 401：401 是"你没登录"，403 是"你登录了但没这个权限"。
/// 混用会让前端不知道是该跳登录页还是提示无权限。
/// </summary>
public static class PermissionEndpointExtensions
{
    /// <summary>权限点声明名。与 <see cref="JwtTokenIssuer"/> 写入的声明保持一致。</summary>
    public const string PermissionClaimType = "perm";

    /// <summary>要求当前用户具备指定权限点。</summary>
    /// <param name="builder">端点构建器。</param>
    /// <param name="permissionCode">权限点编码，如 <c>outbound.pick.submit</c>。</param>
    public static RouteHandlerBuilder RequirePermission(this RouteHandlerBuilder builder, string permissionCode)
    {
        builder.AddEndpointFilter(PermissionFilter(permissionCode));
        return builder;
    }

    /// <summary>
    /// 给整个路由组加同一权限点要求。
    /// 主数据的写操作全部需要 <c>masterdata.write</c>，逐个端点写一遍既啰嗦又容易漏。
    /// </summary>
    public static RouteGroupBuilder RequirePermission(this RouteGroupBuilder builder, string permissionCode)
    {
        builder.AddEndpointFilter(PermissionFilter(permissionCode));
        return builder;
    }

    private static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> PermissionFilter(
        string permissionCode) =>
        async (context, next) =>
        {
            var user = context.HttpContext.User;

            if (user.Identity?.IsAuthenticated != true)
            {
                return Results.Unauthorized();
            }

            var hasPermission = user.FindAll(PermissionClaimType)
                .Any(claim => string.Equals(claim.Value, permissionCode, StringComparison.Ordinal));

            return hasPermission ? await next(context) : Results.Forbid();
        };
}
