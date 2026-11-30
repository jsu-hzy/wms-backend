using System.Text;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Wms.Api.Endpoints;
using Wms.Api.Middleware;
using Wms.Api.Security;
using Wms.Application.Identity;
using Wms.Application.Inbound.Validators;
using Wms.Application.MasterData.Validators;
using Wms.Contracts.Inbound;
using Wms.Contracts.MasterData;
using Wms.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ── 服务注册区 ────────────────────────────────────────────────
// 顺序不影响结果，但保持"先基础设施、后业务"的阅读顺序

builder.Services.AddOpenApi();

// ProblemDetails 是 RFC 9457 定义的错误响应格式，前端可以用同一套逻辑处理所有错误。
// 统一在扩展字段挂 traceId：422 / 409 / 500 三类错误都由这一处覆盖，
// 不去 GlobalExceptionHandler 里逐个 new ProblemDetails 加，避免漏掉某一类。
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
});

// 全局异常处理：DomainException → 422，其他 → 500
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// 持久化：每个域一个 DbContext、一处注册。
// 连接串缺失时立刻抛异常而不是退化成空串 —— 启动即失败好过运行到第一个请求才 500。
var connectionString = builder.Configuration.GetConnectionString("WmsDb")
    ?? throw new InvalidOperationException("缺少连接串 ConnectionStrings:WmsDb，请检查 appsettings.json。");

// 事务协调：同库多上下文共享一个事务，必须在各域注册之前
builder.Services.AddTransactionCoordination();

builder.Services.AddMasterDataPersistence(connectionString);
builder.Services.AddIdentityPersistence(connectionString);
builder.Services.AddInboundPersistence(connectionString);
builder.Services.AddInventoryPersistence(connectionString);
builder.Services.AddOutboundPersistence(connectionString);

// ── 认证与授权 ────────────────────────────────────────────────
// 必须在 AddMasterDataPersistence 之后注册：它内部的 TryAdd 会先占位，
// 这里后注册的实现优先级更高，审计字段才会记真实登录名而不是 system
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserProvider, HttpContextCurrentUserProvider>();
builder.Services.AddHostedService<Wms.Api.Outbox.OutboxDispatcher>();

// 每日维护在测试宿主里必须关闭（WmsApiFactory 设 Maintenance__Enabled=false），
// 否则后台任务会在用例运行期间改测试库，症状是用例随机红、重跑又绿。
if (builder.Configuration.GetValue("Maintenance:Enabled", false))
{
    builder.Services.AddHostedService<Wms.Api.Maintenance.DailyMaintenanceWorker>();
}

builder.Services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();

// 必须显式 Configure：JwtTokenIssuer 通过 IOptions<JwtOptions> 拿配置，
// 少了这一行它拿到的是默认实例（Key 为空串），直到签发令牌时才炸
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("缺少 Jwt 配置节，请检查 appsettings.json。");

// 启动即校验：密钥太短会让 HS256 的安全性大打折扣；
// 非开发环境还拒绝开发默认密钥，避免把测试密钥带上线
JwtOptions.EnsureSafeForEnvironment(builder.Environment.EnvironmentName, jwtOptions.Key);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            ValidateLifetime = true,

            // 默认容忍 5 分钟时钟偏差。缩到 30 秒：令牌过期后应尽快失效，
            // 同时仍能吸收容器间的小幅时钟漂移
            ClockSkew = TimeSpan.FromSeconds(30),

            // 让 User.Identity.Name 取 sub 声明（登录名），避免到处写 FindFirst
            NameClaimType = "sub"
        };
    });

builder.Services.AddAuthorization();

// 校验器注册在组合根：Application 只负责"规则怎么写"，不关心容器怎么装配。
// 每个请求 DTO 一个校验器，按需注册，避免一次性扫程序集带来的隐式依赖。
builder.Services.AddScoped<IValidator<CreateMaterialRequest>, CreateMaterialRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateMaterialRequest>, UpdateMaterialRequestValidator>();
builder.Services.AddScoped<IValidator<CreateUnitRequest>, CreateUnitRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateUnitRequest>, UpdateUnitRequestValidator>();
builder.Services.AddScoped<IValidator<CreatePartnerRequest>, CreatePartnerRequestValidator>();
builder.Services.AddScoped<IValidator<UpdatePartnerRequest>, UpdatePartnerRequestValidator>();
builder.Services.AddScoped<IValidator<CreateWarehouseRequest>, CreateWarehouseRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateWarehouseRequest>, UpdateWarehouseRequestValidator>();
builder.Services.AddScoped<IValidator<CreateZoneRequest>, CreateZoneRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateZoneRequest>, UpdateZoneRequestValidator>();
builder.Services.AddScoped<IValidator<CreateLocationRequest>, CreateLocationRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateLocationRequest>, UpdateLocationRequestValidator>();
builder.Services.AddScoped<IValidator<CreateEmployeeRequest>, CreateEmployeeRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateEmployeeRequest>, UpdateEmployeeRequestValidator>();
builder.Services.AddScoped<IValidator<SetEmployeeZonesRequest>, SetEmployeeZonesRequestValidator>();
builder.Services.AddScoped<IValidator<CreateUnitConversionRequest>, CreateUnitConversionRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateUnitConversionRequest>, UpdateUnitConversionRequestValidator>();

builder.Services.AddScoped<IValidator<CreateReceiptOrderRequest>, CreateReceiptOrderRequestValidator>();
builder.Services.AddScoped<IValidator<ReceiveLineRequest>, ReceiveLineRequestValidator>();
builder.Services.AddScoped<IValidator<SubmitInspectionRequest>, SubmitInspectionRequestValidator>();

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
// 顺序有讲究：异常处理必须放在最外层，才能兜住后面所有环节抛出的异常。
// TraceId 又在异常处理之前：否则异常处理器打的日志落在作用域之外，串不起来。
app.UseMiddleware<RequestContextMiddleware>();

app.UseExceptionHandler();

// 顺序不能反：先认证（你是谁），再授权（你能做什么）。
// 反过来授权阶段拿不到用户身份，所有受保护接口都会 401。
app.UseAuthentication();
app.UseAuthorization();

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

// 持久化自检：验证"实体映射 ↔ 真实数据库"对得上，不参与 /health 的存活判定
app.MapPersistenceHealthEndpoints();

// ── 主数据写操作权限守卫 ──────────────────────────────────────
// 为什么用路径守卫而不是端点过滤器？
// 主数据写操作共十几处，逐处挂过滤器时"漏挂一个"就是一个后门，而且很难在评审中发现。
// 这里用一个粗粒度权限点（masterdata.write）覆盖整片写操作，漏挂的概率为零。
// 代价是它与路由前缀绑定：改前缀必须同步改这里，所以只用于这种"整片同权限"的场景；
// 像 outbound.pick.submit 这种细粒度、与具体端点一一对应的权限，仍用
// RequirePermission 端点过滤器（见 Security/PermissionEndpointExtensions.cs）。
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api/master-data")
               && !HttpMethods.IsGet(context.Request.Method)
               && !HttpMethods.IsHead(context.Request.Method),
    branch => branch.Use(async (context, next) =>
    {
        var granted = context.User.FindAll(PermissionEndpointExtensions.PermissionClaimType)
            .Any(claim => claim.Value == "masterdata.write");

        if (!granted)
        {
            // 401 是"没登录"，403 是"登录了但没这个权限"
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    }));

// 入库写操作按动作分权：
//   收货/取消 → inbound.receive，质检/拒收处置 → inbound.inspect，上架 → inbound.putaway
// 以前整片都是 inbound.receive —— 收货员等于同时拥有放行不良品的权力
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api/inbound")
               && !HttpMethods.IsGet(context.Request.Method)
               && !HttpMethods.IsHead(context.Request.Method),
    branch => branch.Use(async (context, next) =>
    {
        var required = ResolveInboundPermission(context.Request.Path);

        var granted = context.User.FindAll(PermissionEndpointExtensions.PermissionClaimType)
            .Any(claim => claim.Value == required);

        if (!granted)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    }));

app.MapAuthEndpoints();

app.MapInboundEndpoints();

// 库存域写操作（盘点建计划 / 开始 / 录数 / 过账）要求 inventory.adjust。
// 删掉裸过账接口后，这里是仅剩的直接改库存入口，必须挂权限点（R06 的后半）
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api/inventory")
               && !HttpMethods.IsGet(context.Request.Method)
               && !HttpMethods.IsHead(context.Request.Method),
    branch => branch.Use(async (context, next) =>
    {
        var granted = context.User.FindAll(PermissionEndpointExtensions.PermissionClaimType)
            .Any(claim => claim.Value == "inventory.adjust");

        if (!granted)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    }));

app.MapInventoryEndpoints();

// 出库写操作按动作分权：
//   建单/释放/领取/开始 → outbound.pick.claim
//   扫码/提交          → outbound.pick.submit
//   发货              → outbound.ship
// 一个人既能领任务又能提交又能发货，等于没有交接。
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api/outbound")
               && !HttpMethods.IsGet(context.Request.Method)
               && !HttpMethods.IsHead(context.Request.Method),
    branch => branch.Use(async (context, next) =>
    {
        var required = ResolveOutboundPermission(context.Request.Path);

        var granted = context.User.FindAll(PermissionEndpointExtensions.PermissionClaimType)
            .Any(claim => claim.Value == required);

        if (!granted)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    }));

app.MapOutboundEndpoints();

app.MapReportEndpoints();

app.MapMasterDataEndpoints();

app.Run();

// 入库写操作 → 需要的权限点。
// 用路径规则而不是逐端点挂过滤器：本项目入库写端点有 7 个，
// 逐处挂时漏一个就是一个越权后门，而且评审很难发现。
// 规则集中在这里，"哪条路径要什么权限"一眼能看全。
static string ResolveInboundPermission(PathString path)
{
    var value = path.Value ?? string.Empty;

    // 让步接收是"明知不合格还放行"，必须比质检多一道授权
    if (value.EndsWith("/concession", StringComparison.OrdinalIgnoreCase))
    {
        return "inbound.concession";
    }

    // 质检与拒收处置是质量岗的职责，不与收货同权
    if (value.Contains("/inspect", StringComparison.OrdinalIgnoreCase)
        || value.Contains("/rejections", StringComparison.OrdinalIgnoreCase))
    {
        return "inbound.inspect";
    }

    // 上架是库内作业，和"收货验收"分开授权
    if (value.EndsWith("/putaway", StringComparison.OrdinalIgnoreCase))
    {
        return "inbound.putaway";
    }

    return "inbound.receive";
}

// 出库写操作 → 需要的权限点（领取、提交、发货三权分立）。
static string ResolveOutboundPermission(PathString path)
{
    var value = path.Value ?? string.Empty;

    if (value.EndsWith("/ship", StringComparison.OrdinalIgnoreCase))
    {
        return "outbound.ship";
    }

    if (value.EndsWith("/scan", StringComparison.OrdinalIgnoreCase)
        || value.EndsWith("/submit", StringComparison.OrdinalIgnoreCase))
    {
        return "outbound.pick.submit";
    }

    return "outbound.pick.claim";
}
