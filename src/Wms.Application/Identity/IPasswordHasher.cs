namespace Wms.Application.Identity;

/// <summary>
/// 密码哈希抽象。
///
/// 为什么算法不在领域层实现？
/// 算法会随安全形势变化（MD5 → SHA1 → PBKDF2 → Argon2）。
/// 领域层的规则只有一条："永不明文保存密码"，这条不会变；
/// 用什么算法、迭代多少次，属于技术实现，换算法不该动领域模型。
/// </summary>
public interface IPasswordHasher
{
    /// <summary>生成哈希（含随机盐），返回可存库的字符串。</summary>
    string Hash(string password);

    /// <summary>
    /// 校验密码。
    /// 实现必须用"恒定时间比较"——普通字符串比较会在第一个不同字节就返回，
    /// 攻击者能通过响应时间差逐字节猜出哈希。
    /// </summary>
    bool Verify(string password, string passwordHash);
}
