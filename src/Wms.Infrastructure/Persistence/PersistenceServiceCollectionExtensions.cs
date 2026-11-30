using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wms.Application.Common;
using Wms.Application.Identity;
using Wms.Application.Inbound;
using Wms.Application.Inventory;
using Wms.Application.MasterData;
using Wms.Application.Outbound;
using Wms.Application.Reports;
using Wms.Application.Stocktake;
using Wms.Infrastructure.Persistence.Outbound.Commands;
using Wms.Infrastructure.Persistence.Outbound.Queries;
using Wms.Infrastructure.Persistence.Reports;
using Wms.Infrastructure.Identity;
using Wms.Infrastructure.Persistence.Inbound;
using Wms.Infrastructure.Persistence.Inbound.Commands;
using Wms.Infrastructure.Persistence.Inbound.Queries;
using Wms.Infrastructure.Persistence.Inventory;
using Wms.Infrastructure.Persistence.Maintenance;
using Wms.Infrastructure.Persistence.Outbound;
using Wms.Infrastructure.Persistence.Identity;
using Wms.Infrastructure.Persistence.Interceptors;
using Wms.Infrastructure.Persistence.MasterData;
using Wms.Infrastructure.Persistence.MasterData.Commands;
using Wms.Infrastructure.Persistence.MasterData.Queries;
using Wms.Infrastructure.Persistence.Numbering;
using Wms.Infrastructure.Persistence.Transactions;
using Wms.Infrastructure.Security;

namespace Wms.Infrastructure.Persistence;

/// <summary>
/// 基础设施层的 DI 注册入口。Api 只调这一个方法，不直接 new 任何 DbContext。
///
/// 为什么 DbContext 用 Scoped？
/// 一个 HTTP 请求内共享同一个上下文，才能让"查询 → 判断 → 写入"看到同一个快照；
/// 请求结束即释放，链接回到连接池。用 Singleton 会把整个请求的数据一直挂在内存里，
/// 更糟的是并发请求共用上下文会直接抛"上下文不支持并发操作"。
///
/// 为什么拦截器也从 DI 取，而不是 new 一个？
/// 因为它依赖 <see cref="ICurrentUserProvider"/>。new 出来就固定成 system 了，
/// M3 接 JWT 后要换成"当前登录用户"，必须走 DI 才能替换。
/// </summary>
public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// 请求级事务协调：让同库的多个 DbContext 共用一个事务。
    ///
    /// 必须在任何域的持久化注册**之前**调用一次，并且只调用一次。
    /// 它不依赖具体 DbContext，只依赖"谁来开启事务"，
    /// 所以放在这里而不是塞进某个域 —— 否则会出现"入库域注册的事务协调器
    /// 却被出库域解析不到"这种隐式耦合。
    /// </summary>
    public static IServiceCollection AddTransactionCoordination(this IServiceCollection services)
    {
        services.TryAddScoped<ITransactionCoordinator, TransactionCoordinator>();
        return services;
    }

    /// <summary>
    /// 注册主数据域的持久化。后续每个域各有一个 DbContext 注册方法，
    /// 保持"一个域一处注册"，避免将来出现一个 3000 行的巨型注册方法。
    /// </summary>
    public static IServiceCollection AddMasterDataPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        // 只注册一次：M3 接入 JWT 时用 TryAdd 之外的注册覆盖它（后注册的优先）
        services.TryAddScoped<ICurrentUserProvider, SystemUserProvider>();
        services.TryAddScoped<AuditSaveChangesInterceptor>();

        services.AddDbContext<MasterDataDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                // 迁移历史表独立命名，和后续其它域的上下文区分开
                sql.MigrationsHistoryTable("__EFMigrationsHistory_MasterData");
                // 瞬时故障重试：网络抖动、SQL Server 重启时自动重试，避免整单失败
                // 不启用 EnableRetryOnFailure：
                // EF 的重试策略与"用户发起的事务"不能共存 —— SaveChanges 一旦检测到
                // CurrentTransaction 不为空就直接抛 InvalidOperationException。
                // 本项目改造后写路径统一由 TransactionCoordinator 开显式事务，
                // 保留重试只会让每次写库都炸，所以这里显式不启用。
                // 代价：瞬时故障不再自动重试，由上层按业务错误处理并重试整个请求。
            });

            options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
        });

        // 读模型：接口定义在 Application，实现留在这里。
        // Api 只依赖接口，因此将来把某个查询换成 Dapper 手写 SQL 时，端点不用改。
        services.AddScoped<IUnitQueries, UnitQueries>();
        services.AddScoped<IMaterialQueries, MaterialQueries>();
        services.AddScoped<IWarehouseQueries, WarehouseQueries>();
        services.AddScoped<IPartnerQueries, PartnerQueries>();
        services.AddScoped<IEmployeeQueries, EmployeeQueries>();
        services.AddScoped<IUnitConversionQueries, UnitConversionQueries>();

        // 单号生成：NumberingRule 表属于主数据域，取号实现也放这里，
        // 其它域只依赖 INumberGenerator 接口（Application/Common）
        services.AddScoped<INumberGenerator, NumberGenerator>();

        // 写用例：实现留在基础设施层，Application 只留接口
        services.AddScoped<IMaterialCommands, MaterialCommands>();
        services.AddScoped<IUnitCommands, UnitCommands>();
        services.AddScoped<IPartnerCommands, PartnerCommands>();
        services.AddScoped<IOrganizationCommands, OrganizationCommands>();
        services.AddScoped<IEmployeeCommands, EmployeeCommands>();
        services.AddScoped<IEmployeeZoneAccess, EmployeeZoneAccess>();
        services.AddScoped<IUnitConversionCommands, UnitConversionCommands>();

        return services;
    }

    /// <summary>
    /// 注册身份权限域的持久化与安全服务。
    ///
    /// 为什么与主数据分开注册？
    /// 这样 Api 的 Program.cs 一眼能看出"这个应用连了几个库上下文"，
    /// 也方便将来把权限库拆到独立实例上（只改这一行的连接串）。
    /// </summary>
    public static IServiceCollection AddIdentityPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        services.TryAddScoped<AuditSaveChangesInterceptor>();

        services.AddDbContext<IdentityDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsHistoryTable("__EFMigrationsHistory_Identity");
                // 不启用 EnableRetryOnFailure：
                // EF 的重试策略与"用户发起的事务"不能共存 —— SaveChanges 一旦检测到
                // CurrentTransaction 不为空就直接抛 InvalidOperationException。
                // 本项目改造后写路径统一由 TransactionCoordinator 开显式事务，
                // 保留重试只会让每次写库都炸，所以这里显式不启用。
                // 代价：瞬时故障不再自动重试，由上层按业务错误处理并重试整个请求。
            });

            options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
        });

        // 密码哈希是无状态的，单例即可（少一次分配，也少一次 DI 解析）
        services.TryAddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();

        // 登录用例依赖 IdentityDbContext（Scoped），所以自己也必须是 Scoped
        services.AddScoped<IAuthService, AuthService>();

        return services;
    }

    /// <summary>
    /// 注册入库域持久化。
    /// </summary>
    public static IServiceCollection AddInboundPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        services.TryAddScoped<AuditSaveChangesInterceptor>();

        services.AddDbContext<InboundDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsHistoryTable("__EFMigrationsHistory_Inbound");
                // 不启用 EnableRetryOnFailure：
                // EF 的重试策略与"用户发起的事务"不能共存 —— SaveChanges 一旦检测到
                // CurrentTransaction 不为空就直接抛 InvalidOperationException。
                // 本项目改造后写路径统一由 TransactionCoordinator 开显式事务，
                // 保留重试只会让每次写库都炸，所以这里显式不启用。
                // 代价：瞬时故障不再自动重试，由上层按业务错误处理并重试整个请求。
            });

            options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
        });

        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IReceiptOrderCommands, ReceiptOrderCommands>();
        services.AddScoped<IReceiptOrderQueries, ReceiptOrderQueries>();

        return services;
    }

    /// <summary>
    /// 注册库存域持久化。这是唯一能改库存的上下文，
    /// 所以它的注册也只在这一个方法里，便于审计"谁拿到了库存写权限"。
    /// </summary>
    public static IServiceCollection AddInventoryPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        services.TryAddScoped<AuditSaveChangesInterceptor>();
        services.TryAddScoped<OutboxSaveChangesInterceptor>();

        services.AddDbContext<InventoryDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsHistoryTable("__EFMigrationsHistory_Inventory");
                // 不启用 EnableRetryOnFailure：
                // EF 的重试策略与"用户发起的事务"不能共存 —— SaveChanges 一旦检测到
                // CurrentTransaction 不为空就直接抛 InvalidOperationException。
                // 本项目改造后写路径统一由 TransactionCoordinator 开显式事务，
                // 保留重试只会让每次写库都炸，所以这里显式不启用。
                // 代价：瞬时故障不再自动重试，由上层按业务错误处理并重试整个请求。
            });

            options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
            options.AddInterceptors(serviceProvider.GetRequiredService<OutboxSaveChangesInterceptor>());
        });

        // 入库专用的库存写入口：入库域只认这个接口，拿不到 InventoryDbContext
        services.AddScoped<IInboundStockWriter, InboundStockWriter>();

        // 对账：接口与后台 Job 复用同一实现，避免两套口径
        services.AddScoped<IInventoryReconciliation, InventoryReconciliation>();

        // 出库专用的库存写入口
        services.AddScoped<IOutboundStockWriter, OutboundStockWriter>();

        // 库存快照写入口：盘点与每日维护共用同一口径
        services.AddScoped<IInventorySnapshotWriter, InventorySnapshotWriter>();

        // 每日维护：对账 + 日结快照（只告警，不自动修）
        services.AddScoped<IDailyMaintenance, DailyMaintenanceRunner>();

        // 盘点专用的库存写入口（第三个 Writer，语义与收发货完全不同）
        services.AddScoped<IStocktakeStockWriter, StocktakeStockWriter>();

        // 盘点单用例（计划 → 任务 → 明细快照 → 过账）
        services.AddScoped<IStocktakeUseCases, StocktakeUseCases>();

        // 报表：只查 vw_ 视图
        services.AddScoped<IReportQueries, ReportQueries>();

        // 库存余额明细（盘点按 BalanceId 过账）
        services.AddScoped<IInventoryQueries, InventoryQueries>();

        return services;
    }

    /// <summary>注册出库域持久化。</summary>
    public static IServiceCollection AddOutboundPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        services.TryAddScoped<AuditSaveChangesInterceptor>();
        services.TryAddScoped<OutboxSaveChangesInterceptor>();

        services.AddDbContext<OutboundDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsHistoryTable("__EFMigrationsHistory_Outbound");
                // 不启用 EnableRetryOnFailure：
                // EF 的重试策略与"用户发起的事务"不能共存 —— SaveChanges 一旦检测到
                // CurrentTransaction 不为空就直接抛 InvalidOperationException。
                // 本项目改造后写路径统一由 TransactionCoordinator 开显式事务，
                // 保留重试只会让每次写库都炸，所以这里显式不启用。
                // 代价：瞬时故障不再自动重试，由上层按业务错误处理并重试整个请求。
            });

            options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
            options.AddInterceptors(serviceProvider.GetRequiredService<OutboxSaveChangesInterceptor>());
        });

        services.AddScoped<IRequisitionCommands, RequisitionCommands>();

        // 运维：孤儿占用巡检与按单号释放（跨域只读 + 复用库存释放逻辑）
        services.AddScoped<IAllocationAdmin, AllocationAdmin>();

        // 拣货作业
        services.AddScoped<IPickTaskCommands, PickTaskCommands>();

        // 出库读模型（要料单列表 / 拣货任务列表）
        services.AddScoped<IOutboundQueries, OutboundQueries>();

        return services;
    }
}
