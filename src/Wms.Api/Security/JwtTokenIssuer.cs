using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Wms.Application.Identity;
using Wms.Domain.Identity;

namespace Wms.Api.Security;

/// <summary>
/// JWT 签发实现。
///
/// 为什么把权限点写进令牌，而不是每次请求都查库？
/// 因为每个请求查一次权限库会把认证做成性能瓶颈（而且多数请求根本不需要权限判断）。
/// 代价是权限变更不能立刻生效 —— 要等令牌过期。本项目的取舍是：
/// 有效期 8 小时（一个班次），权限调整后提示用户重新登录。
/// 如果将来需要"立即撤权"，就要引入令牌黑名单或把权限查询加回请求管道。
/// </summary>
public sealed class JwtTokenIssuer(IOptions<JwtOptions> options) : ITokenIssuer
{
    private readonly JwtOptions _options = options.Value;

    public IssuedToken Issue(AppUser user, IReadOnlyCollection<string> permissions)
    {
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddMinutes(_options.ExpiresMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.UserName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("display_name", user.DisplayName),
            new("uid", user.Id.ToString())
        };

        // 员工 Id 写进令牌：领取任务等作业动作的"操作人"必须来自登录身份，
        // 不能由客户端传 —— 否则任何人都能冒用别人的工号领任务（追责会追错人）。
        if (user.EmployeeId is long employeeId)
        {
            claims.Add(new Claim("employee_id", employeeId.ToString()));
        }

        // 每个权限点一条 perm 声明。声明数量少（一期内 6~30 个），
        // 令牌体积可控；若将来到几百个，就该改成只放角色编码
        claims.AddRange(permissions.Select(code => new Claim("perm", code)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key)),
                SecurityAlgorithms.HmacSha256)
        };

        var handler = new JsonWebTokenHandler();
        return new IssuedToken(handler.CreateToken(descriptor), expiresAt);
    }
}
