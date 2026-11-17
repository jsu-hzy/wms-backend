using System.Security.Claims;
using Wms.Infrastructure.Persistence;

namespace Wms.Api.Security;

/// <summary>
/// 从 HttpContext 读取当前登录人，供审计拦截器使用。
///
/// 为什么要替换掉 <c>SystemUserProvider</c>？
/// M3 之前所有审计字段都是 "system"，那等于没有审计 ——
/// 出问题时无法回答"这条记录是谁改的"。
/// 换成这个实现后，凡是带登录态的请求，审计字段都会记真实登录名；
/// 后台 Job、迁移脚本这类无登录上下文的写入仍记为 system（语义清晰：系统自动所为）。
///
/// 注意 Company 参数没有出现：这里只取登录名（<c>sub</c> 声明），
/// 与数据库列 nvarchar(50) 对齐。
/// </summary>
internal sealed class HttpContextCurrentUserProvider(IHttpContextAccessor httpContextAccessor) : ICurrentUserProvider
{
    /// <summary>无登录上下文时使用的操作人名称，与数据库默认值保持一致。</summary>
    private const string SystemUser = "system";

    public string UserName
    {
        get
        {
            var principal = httpContextAccessor.HttpContext?.User;

            if (principal?.Identity?.IsAuthenticated != true)
            {
                return SystemUser;
            }

            var name = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                       ?? principal.FindFirstValue("sub");

            return string.IsNullOrWhiteSpace(name) ? SystemUser : name;
        }
    }
}
