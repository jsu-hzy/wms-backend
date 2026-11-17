using System.Text.Json.Serialization;
using Wms.Api.Endpoints;
using Wms.Api.Middleware;

var builder = WebApplication.CreateBuilder(args);

// ── 服务注册区 ────────────────────────────────────────────────
// 顺序不影响结果，但保持"先基础设施、后业务"的阅读顺序

builder.Services.AddOpenApi();

// ProblemDetails 是 RFC 9457 定义的错误响应格式，前端可以用同一套逻辑处理所有错误
builder.Services.AddProblemDetails();

// 全局异常处理：DomainException → 422，其他 → 500
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    // 缩进输出：演示和调试时一眼看清结构，生产环境可以关掉
    options.SerializerOptions.WriteIndented = true;

    // 枚举序列化成名字而不是数字："WaitClaim" 比 1 可读得多，
    // 也避免了"改了枚举顺序导致前端解析错位"这种事故
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

// ── 中间件管道区 ──────────────────────────────────────────────
// 顺序有讲究：异常处理必须放在最外层，才能兜住后面所有环节抛出的异常

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    // /openapi/v1.json 是机器可读的接口描述，
    // 后续可以用它自动生成前端 TypeScript 客户端，避免手写 DTO 对不上
    app.MapOpenApi();

    // 开发环境不强制跳 HTTPS：本地用 curl / .http 文件调用更方便，
    // 生产环境由网关或 UseHttpsRedirection 统一处理
}

// 健康检查：容器编排、负载均衡靠它判断实例是否活着
app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    service = "Wms.Api",
    time = DateTimeOffset.UtcNow
}))
.WithTags("系统")
.WithSummary("健康检查");

app.MapDemoEndpoints();

app.Run();
