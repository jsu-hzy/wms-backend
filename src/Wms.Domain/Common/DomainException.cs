namespace Wms.Domain.Common;

/// <summary>
/// 领域异常：表示「业务规则不允许」，而不是「程序写错了」。
///
/// 和普通 <see cref="Exception"/> 的区别（这条决定了全局异常处理怎么写）：
/// 1. 这类异常是<b>可预期</b>的 —— 用户扫错标签、库存不足，都会走到这里，
///    所以全局异常中间件应该把它转成 409 或 422 返回，而不是 500。
/// 2. 不需要记 Error 级别日志。真正的 500 才需要报警，
///    业务校验失败一天几千次是正常的，记成 Error 会把告警淹掉。
///
/// 反面例子：库存不足时返回 <c>return BadRequest("库存不足")</c>。
/// 这样写业务规则就散落在 Controller 里，换一个入口（比如后台任务）就漏掉了。
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string message) : base(message)
    {
    }

    public DomainException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
