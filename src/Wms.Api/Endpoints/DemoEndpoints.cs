using Wms.Contracts.Demo;
using Wms.Domain.Common;
using Wms.Domain.Outbound;

namespace Wms.Api.Endpoints;

/// <summary>
/// 演示用端点。目的不是提供业务功能，而是把领域层的能力"露出来"，方便观察和讲清原理。
///
/// 设计上的讲究：端点里只有「把 HTTP 输入翻译成领域调用」这一件事，
/// 没有任何业务判断 —— 所有规则都在 PickTask 里。
/// 如果哪天要把这套逻辑搬到后台任务里，改一行都不用动。
/// </summary>
public static class DemoEndpoints
{
    public static IEndpointRouteBuilder MapDemoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/demo")
            .WithTags("演示 · 领域逻辑可视化");

        group.MapPost("/pick-task/flow", RunPickTaskFlow)
            .WithSummary("按给定动作序列执行拣货任务单状态机，返回每一步的结果")
            .WithDescription("""
                用它可以直观看到「状态机白名单」是怎么拦住非法操作的。
                例：actions = ["claim","start","scan:3","claim","submit"]
                第 4 步 claim 会失败，因为已经开始拣货的任务单不能再被领取。
                """);

        return app;
    }

    private static IResult RunPickTaskFlow(PickTaskFlowRequest request)
    {
        if (request.RequiredQty <= 0m)
        {
            return Results.BadRequest(new { message = "RequiredQty 必须大于 0。" });
        }

        PickTask task;
        try
        {
            // 演示用：预留量取与需求量相同，模拟"库存充足"的理想情况
            task = PickTask.Create(
                taskNo: "PICK-DEMO-0001",
                requisitionNo: "REQ-DEMO-0001",
                warehouseId: 1,
                zoneId: 2,
                materialId: 1,
                unitCode: "KG",
                requiredQuantity: Quantity.Of(request.RequiredQty),
                allocatedQuantity: Quantity.Of(request.RequiredQty));
        }
        catch (DomainException ex)
        {
            return Results.BadRequest(new { message = ex.Message });
        }

        var initialStatus = task.Status.ToString();
        var steps = new List<PickTaskFlowStep>(request.Actions.Count);

        for (var i = 0; i < request.Actions.Count; i++)
        {
            var action = request.Actions[i];
            try
            {
                Execute(task, action);
                steps.Add(new PickTaskFlowStep(
                    Index: i + 1,
                    Action: action,
                    Success: true,
                    Status: task.Status.ToString(),
                    PickedQty: task.PickedQuantity.Value,
                    Message: null));
            }
            catch (DomainException ex)
            {
                // 失败的步骤不改状态，但要把原因如实带回去 —— 这正是演示的价值所在
                steps.Add(new PickTaskFlowStep(
                    Index: i + 1,
                    Action: action,
                    Success: false,
                    Status: task.Status.ToString(),
                    PickedQty: task.PickedQuantity.Value,
                    Message: ex.Message));
            }
        }

        return Results.Ok(new PickTaskFlowResponse(
            InitialStatus: initialStatus,
            FinalStatus: task.Status.ToString(),
            PickedQty: task.PickedQuantity.Value,
            Steps: steps));
    }

    /// <summary>
    /// 把动作字符串翻译成领域方法调用。
    /// 这里刻意不写业务校验 —— 校验全在 PickTask 里，重复写会变成两套规则。
    /// </summary>
    private static void Execute(PickTask task, string action)
    {
        var parts = action.Split(':', 2, StringSplitOptions.TrimEntries);
        var verb = parts[0].ToLowerInvariant();

        switch (verb)
        {
            case "claim":
                task.Claim(operatorId: 1);
                break;

            case "start":
                task.StartPicking();
                break;

            case "scan":
                if (parts.Length < 2 || !decimal.TryParse(parts[1], out var qty))
                {
                    throw new DomainException($"scan 动作需要数量，例如 scan:5。收到：{action}");
                }

                task.Scan(Quantity.Of(qty));
                break;

            case "submit":
                task.Submit();
                break;

            case "cancel":
                task.Cancel("演示取消");
                break;

            default:
                throw new DomainException($"未知动作：{action}。支持 claim/start/scan:N/submit/cancel。");
        }
    }
}
