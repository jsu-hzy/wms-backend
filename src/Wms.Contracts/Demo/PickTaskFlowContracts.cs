namespace Wms.Contracts.Demo;

/// <summary>
/// 状态机演示请求：给定需求数量，按顺序执行一串动作。
///
/// 为什么要有这个"演示"接口？
/// 1. 写业务的人能立刻看到状态机怎么走，不用起前端、不用连数据库；
/// 2. 做原理动画时，前端可以直接调它拿每一步的真实结果，而不是假数据；
/// 3. 它本身就是一份"可执行的接口文档"。
/// 正式业务接口（S4 之后）会替换掉它，但方法论保留。
/// </summary>
/// <param name="RequiredQty">需求数量</param>
/// <param name="Actions">
/// 动作序列，支持：
/// claim（领取）、start（开始拣货）、scan:5（扫 5 个）、submit（提交）、cancel（取消）
/// </param>
public sealed record PickTaskFlowRequest(
    decimal RequiredQty,
    IReadOnlyList<string> Actions);

/// <summary>单步执行结果。</summary>
public sealed record PickTaskFlowStep(
    int Index,
    string Action,
    bool Success,
    string Status,
    decimal PickedQty,
    string? Message);

/// <summary>完整执行轨迹。</summary>
public sealed record PickTaskFlowResponse(
    string InitialStatus,
    string FinalStatus,
    decimal PickedQty,
    IReadOnlyList<PickTaskFlowStep> Steps);
