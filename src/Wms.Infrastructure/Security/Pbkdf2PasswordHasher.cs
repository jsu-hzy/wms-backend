using System.Security.Cryptography;
using System.Text;
using Wms.Application.Identity;

namespace Wms.Infrastructure.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 密码哈希。
///
/// 为什么不用 MD5/SHA256 直接哈希？
/// 因为它们算得太快 —— 一张显卡每秒能试几十亿个，加盐也挡不住彩虹表和暴力枚举。
/// PBKDF2 通过"迭代 10 万次"人为把单次校验成本提高，让离线爆破变得不划算。
///
/// 为什么把迭代次数写进哈希串里？
/// 因为安全策略会升级（今天 10 万次，明年可能要 60 万次）。
/// 存了迭代次数，老密码还能用老参数校验，用户下次登录时再按新参数重算 ——
/// 否则升级算法就意味着所有人必须重置密码。
///
/// 存储格式：<c>PBKDF2$迭代次数$Base64(盐)$Base64(密钥)</c>
/// </summary>
internal sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    /// <summary>算法标识，同时用于将来支持多种算法。</summary>
    private const string Algorithm = "PBKDF2";

    /// <summary>盐长度：16 字节（128 位）。每个用户独立随机盐，防止彩虹表与"同密码同哈希"。</summary>
    private const int SaltSize = 16;

    /// <summary>派生密钥长度：32 字节（256 位），与 SHA256 输出一致。</summary>
    private const int KeySize = 32;

    /// <summary>迭代次数。取 10 万是"普通服务器登录耗时可接受（约 50ms）"与"爆破成本高"的折中。</summary>
    private const int Iterations = 100_000;

    public string Hash(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("密码不能为空。", nameof(password));
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        return $"{Algorithm}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public bool Verify(string password, string passwordHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(passwordHash))
        {
            return false;
        }

        // 存的是占位符或别的格式（如种子数据里的 PLACEHOLDER_...）时直接判定失败，
        // 而不是抛异常 —— 登录接口不该因为一条脏数据返回 500
        var parts = passwordHash.Split('$');
        if (parts.Length != 4 || !string.Equals(parts[0], Algorithm, StringComparison.Ordinal))
        {
            return false;
        }

        if (!int.TryParse(parts[1], out var iterations) || iterations <= 0)
        {
            return false;
        }

        byte[] salt;
        byte[] expectedKey;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expectedKey = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        var actualKey = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expectedKey.Length);

        // 固定时间比较：普通 == 会在第一个不同字节提前返回，
        // 攻击者能靠响应时间差一位一位试出正确哈希
        return CryptographicOperations.FixedTimeEquals(actualKey, expectedKey);
    }
}
