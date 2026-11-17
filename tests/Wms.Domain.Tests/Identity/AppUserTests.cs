using Wms.Domain.Common;
using Wms.Domain.Identity;

namespace Wms.Domain.Tests.Identity;

/// <summary>
/// 登录账号的规则测试。
///
/// 重点在锁定策略：连续失败 5 次锁号，是为了挡住慢速暴力破解。
/// 这条规则如果不测，某次重构把它改没了，代码照样编译、接口照样返回 422，
/// 只有被撞库时才会发现 —— 而那时候已经晚了。
/// </summary>
public sealed class AppUserTests
{
    private static AppUser NewUser() => AppUser.Create("admin", "PBKDF2$100000$c2FsdA==$aGFzaA==", "系统管理员");

    [Fact]
    public void 新建账号默认启用且未锁定()
    {
        var user = NewUser();

        Assert.True(user.IsActive);
        Assert.False(user.IsLocked);
        Assert.Equal(0, user.FailedLoginCount);
        Assert.True(user.CanLogin());
    }

    [Fact]
    public void 连续失败达到阈值应锁定账号()
    {
        var user = NewUser();

        for (var i = 0; i < AppUser.MaxFailedLoginAttempts; i++)
        {
            user.RegisterLoginFailure();
        }

        Assert.True(user.IsLocked);
        Assert.False(user.CanLogin());
        Assert.Equal(AppUser.MaxFailedLoginAttempts, user.FailedLoginCount);
    }

    [Fact]
    public void 登录成功应清零失败次数()
    {
        var user = NewUser();
        user.RegisterLoginFailure();
        user.RegisterLoginFailure();

        user.RegisterLoginSuccess(DateTime.Now);

        Assert.Equal(0, user.FailedLoginCount);
        Assert.NotNull(user.LastLoginAt);
    }

    [Fact]
    public void 改密码应同时解锁并清零失败次数()
    {
        var user = NewUser();

        for (var i = 0; i < AppUser.MaxFailedLoginAttempts; i++)
        {
            user.RegisterLoginFailure();
        }

        user.ChangePassword("PBKDF2$100000$bmV3c2FsdA==$bmV3aGFzaA==");

        // 改完密码还登不进去，用户会以为密码没改成功
        Assert.False(user.IsLocked);
        Assert.Equal(0, user.FailedLoginCount);
        Assert.True(user.CanLogin());
    }

    [Fact]
    public void 停用后不能登录()
    {
        var user = NewUser();

        user.Deactivate();

        Assert.False(user.CanLogin());
    }

    [Fact]
    public void 密码哈希为空应被拒绝()
    {
        // 领域层不接触明文密码，但必须保证"传进来的不是空的"，
        // 否则会出现空哈希账号 —— 任何密码都校验失败，账号等于废了
        Assert.Throws<DomainException>(() => AppUser.Create("u1", "   ", "用户一"));
    }
}
