namespace Wms.Application.Common;

/// <summary>
/// 单号生成器：按规则编码取下一个可用单号。
///
/// 为什么单号必须服务端生成，而不是让客户端传？
/// 1. 客户端传号，两个人同时建单就会撞号，唯一索引只能报错、不能自愈；
/// 2. 号段规则（前缀、日期、位数、跨天重置）属于业务配置，
///    放在前端等于把配置权交给了每一个调用方；
/// 3. 断号、跳号无法解释，盘点对账时"单据序号对不上"会变成长期悬案。
///
/// 接口放在 Application，实现留在 Infrastructure（走数据库原子自增），
/// 领域与用例都不关心号是怎么来的。
/// </summary>
public interface INumberGenerator
{
    /// <summary>
    /// 取下一个单号。规则不存在时抛业务异常，而不是返回一个兜底号 ——
    /// 兜底号会让"规则没配"这件事静默存在很久，直到某天发现单号格式全乱。
    /// </summary>
    /// <param name="ruleCode">规则编码，如 RECEIPT / PICK / TRANSFER。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<string> NextAsync(string ruleCode, CancellationToken cancellationToken);
}
