# AGENTS.md — 给 AI 编码助手的项目契约

> 这份文件是**交接契约**，不是给人看的说明书（人看 `README.md` 和 `docs/03`）。
> 接手本项目前必须先读完本文，其中「架构铁律」和「禁止事项」是硬约束，不得自行放宽。

---

## 1. 项目是什么

制造业 WMS（仓库管理系统）后端。ASP.NET Core 10 + EF Core + SQL Server，前后端分离。

**定位**：作者投 C#/.NET 开发岗的**主力技术项目**，会被面试官逐行追问。
所以评判标准不是"能跑"，而是"**每一处设计都能说清为什么，且经得起反问**"。

**作者画像**（影响你怎么写代码）：
- C# 培训级水平，独立手写 CRUD 有困难，但有 4 个月制造业 WMS 实习经历（Apriso 平台）
- 主要用 AI 开发，重点在**理解结构思维和面试技术点**，不在手敲
- 因此：注释要解释「为什么这么做、不这么做会怎样」，而不只是描述代码在干什么

---

## 2. 环境（已配好，不要改）

| 项 | 值 | 注意 |
|---|---|---|
| .NET SDK | `10.0.404`，位于 `D:\01-DevEnv\dotnet10` | 用户 PATH 首位已加，但**对 `dotnet` 命令不生效**（原因见下方规则 2），必须写完整路径 |
| 解决方案文件 | **`Wms.slnx`**（.NET 10 新格式） | 写 `.sln` 会报"找不到解决方案" |
| 数据库 | SQL Server 2022 Developer，默认实例 `MSSQLSERVER` | 已运行，Windows 身份验证 |
| Redis | 已安装并运行 | 阶段五才用 |

**三条硬性环境规则**：

1. **不要设 `DOTNET_ROOT`** —— 设了会让 C 盘那些 net8/net9 老项目找不到运行时。
2. **裸写 `dotnet` 解析到的是 9.0.302，不是 10.0.404**（2026-11-17 实测，非配置失误）：
   机器级 PATH 里有 `C:\Program Files\dotnet\`，Windows 拼进程 PATH 时机器级整体排在用户级之前，
   于是用户 PATH 首位的 `D:\01-DevEnv\dotnet10` 被它盖住。而 `global.json` 锁死 `10.0.404`，
   所以走 PATH 必然报"找不到 SDK 10.0.404"。
   因此：**一律用完整路径** `D:\01-DevEnv\dotnet10\dotnet.exe`，不要为此改 `global.json`、降 `TargetFramework` 或设 `DOTNET_ROOT`。
3. **不要用 `dotnet add reference`** —— SDK 10.0.404 上会报 `codestyle targets` 路径错误。
   加引用请**手写 csproj** 的 `<ProjectReference>`。

---

## 3. 架构铁律（违反即错，改之前必须问作者）

### 3.1 依赖方向

```
Api ──→ Application ──→ Domain
 │            ↑
 └──→ Contracts ──→ Domain
Infrastructure ──→ Application（实现其接口）
```

- `Wms.Domain` **不得**引用 EF Core、ASP.NET Core、任何 NuGet 包（纯 C#）
- `Wms.Application` **不得**出现 `Microsoft.EntityFrameworkCore` 的 PackageReference
- `Wms.Infrastructure` **不得**被 Application 引用（只能被 Api 引用做 DI 注册）

### 3.2 库存写入口唯一

库存表（`InventoryBalance` / `InventoryTransaction`）的写权限**只属于 Inventory 域**。
入库、出库、盘点**都不得直接改库存表**，必须调对应接口：

```csharp
IInboundStockWriter    // 入库域用
IOutboundStockWriter   // 出库域用
IStocktakeStockWriter  // 盘点域用
```

**不要**把它们合并成一个 `IInventoryService`（会变成上帝接口）。

### 3.3 业务规则必须在领域层

- Controller / Endpoint **不得**出现业务 if/else（只能做输入翻译和结果返回）
- 状态只能通过领域方法迁移（`Claim()` / `Submit()` 等），实体的 `Status` 保持 `private set`
- 检验标准：**把 Controller 全删掉，业务规则还在不在**

### 3.4 领域事件走 Outbox

不允许在聚合内直接 Publish 事件。事件与业务数据必须**同一事务**写入 `OutboxMessage` 表，
由后台 Job 投递。原因：直接 Publish 会在事务回滚时产生"数据没落库但事件已发出"。

### 3.5 报表只查视图

`Report` 域只能查 `vw_` 前缀的 SQL 视图，**不得**直接 join 业务表。
视图是防腐层，改表结构时只需改视图，不会让报表连带崩掉。

---

## 4. 技术选型（已定，不要擅自替换）

| 用途 | 已定 | 明确不用 | 原因 |
|---|---|---|---|
| ORM 写 | EF Core | Dapper 写 | 要变更追踪和迁移 |
| 复杂查询/报表 | Dapper + 手写 SQL | EF Core 翻译 | 多表聚合翻译质量差 |
| 校验 | FluentValidation | DataAnnotations 做主校验 | 跨字段/条件校验表达不了 |
| 对象映射 | 手写 `record` 投影 | **AutoMapper** | 运行期才报错，改字段名易漏 |
| 日志 | Serilog | 内置 ILogger 裸用 | 要按 `OrderNo` 检索 |
| 认证 | JWT + RBAC 权限点 | Session / Cookie | 前后端分离 + 移动端 |
| 缓存 | Redis（仅字典/单号/分布式锁） | Redis 锁保护库存事务 | 库存一致性交给数据库 |
| 前端 | Vue 3 + Element Plus | React / Blazor | 作者已有 Vue 基础 |

---

## 5. 代码规范

### 5.1 数量与精度（最容易犯的错）

```csharp
// ❌ 禁止
public float Quantity { get; set; }
public decimal Quantity { get; set; }        // 库存数量禁止裸 decimal

// ✅ 必须
public Quantity Quantity { get; set; }       // Wms.Domain.Common.Quantity
```

- 数据库列：`decimal(18,4)`，与 `Quantity.Scale = 4` 严格一致
- 禁止 `float` / `double` 表示任何数量、金额

### 5.2 状态

- 每种单据**独立枚举**，禁止复用（避免"同一个 1 在不同单据含义不同"）
- 枚举显式赋值（`WaitClaim = 1`），不要依赖默认顺序
- 禁止用 `char` / `int` 存状态到数据库

### 5.3 命名与注释

- 类/方法/属性 `PascalCase`；局部变量/参数 `camelCase`；私有字段 `_camelCase`；接口 `I` 前缀
- 命名空间一律 `Wms.<层>.<域>`，file-scoped namespace
- 注释**用中文**，且必须回答「**为什么**」，不是「是什么」
- 每个 public 类顶部要说明：它解决什么问题 + 不用它会出什么事
- 反例：`// 设置状态` —— 这是废话，删掉
- 正例：`// 只允许 WaitClaim 状态：已领取的单被再领一次，两个人会拣同一批货`

### 5.4 异常

- 业务规则不允许 → 抛 `DomainException`（会被全局中间件转成 422）
- 程序错误 → 让它自然抛（500），**不要 try-catch 吞掉**
- 禁止 `catch (Exception) { }` 空捕获

---

## 6. 验收标准（每次改完必须自检）

```powershell
cd E:\04-Projects\WmsBackend

# 1. 编译必须 0 警告 0 错误
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx --nologo

# 2. 测试必须全绿
D:\01-DevEnv\dotnet10\dotnet.exe test tests/Wms.Domain.Tests --nologo
```

- 新增业务规则 → **必须**同步新增对应测试
- 改了架构约定 → **必须**同步更新 `docs/` 对应文档
- 交付时必须报告：改了哪些文件、编译结果、测试结果

---

## 7. 当前进度

### 已完成

| 层 | 内容 |
|---|---|
| 骨架 | 7 个项目、四层引用、`Directory.Build.props`、`.editorconfig`、`global.json` |
| `Wms.Domain/Common` | `Entity`、`AggregateRoot`、`Quantity`、`DomainException`、`IDomainEvent` |
| `Wms.Domain/Inventory` | `InventoryBalance`（三数量口径 + 乐观锁）、`InventoryStatus`、`StockMoveType` |
| `Wms.Domain/Outbound` | `PickTask`（状态机）、`PickTaskStatus`、`PickTaskSubmittedEvent` |
| `Wms.Contracts` | `PickTaskFlowRequest/Response` |
| `Wms.Api` | `Program.cs`、`GlobalExceptionHandler`（422/500 分流）、`DemoEndpoints` |
| 测试 | `Wms.Domain.Tests` 19 个，全绿 |
| **数据库** | **41 张表已建并实测通过**，脚本 `docs/sql/01~06`，设计说明 `docs/04-数据库设计.md` |

**健康基线（2026-11-17 复验，交接时对照）**

```powershell
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx --nologo   # 0 警告 0 错误
D:\01-DevEnv\dotnet10\dotnet.exe test  Wms.slnx --nologo   # 通过 19 / 失败 0 / 跳过 0
```

### 空着的（有意为之）

- `Wms.Application`：用例编排要等 DbContext 落地
- `Wms.Infrastructure`：**表已建好，EF Core 映射还没写**（S2 剩余部分）
- 审计字段（CreatedAt/UpdatedAt）：要和 EF Core 拦截器一起做
- `Wms.Api.Tests`：只有 csproj，一个测试都没有（集成测试等 S3 有接口后再写）；跑 `test Wms.slnx` 会提示"没有可用测试"，属正常，不是故障

---

## 8. 下一步任务（S2 剩余：EF Core 映射）

**表结构已完成**（41 张表，见 `docs/04-数据库设计.md` 与 `docs/sql/`），
接下来把这些表映射到 C#：

1. **实体类**：`Wms.Domain` 里按域补实体（`InventoryBalance`、`PickTask` 已有）
2. **DbContext 按域拆**：`MasterDataDbContext` / `InboundDbContext` / `InventoryDbContext` / `OutboundDbContext`
   —— **不要**建一个含 41 张表的大 DbContext
3. **实体配置**：每个实体一个 `IEntityTypeConfiguration<T>` 文件；
   `RowVersion` 用 `.IsRowVersion()`；数量列用 `.HasPrecision(18, 4)`
4. **迁移**：`dotnet ef migrations add InitialCreate`，
   并验证 `dotnet ef migrations script --idempotent` 能生成可执行脚本
5. **对账 Job**：`SUM(流水) == 余额` 的日检任务（库存可信度的最后一道保险）

### 已定决策（不要再问，也不要改）

| 项 | 结论 |
|---|---|
| 主键 | `bigint IDENTITY`，C# 对应 `long` |
| 流水表分区 | **先不分**，但聚集索引已按 `(OccurredAt, Id)` 建好，将来加分区不用重建表 |
| 单号生成 | `NumberingRule` 表 + `UPDATE ... OUTPUT` 原子取号（不用 SEQUENCE，不用 Redis） |
| 库存粒度 | 必须挂 `LabelId`，不允许"无标签库存" |

### 数据库执行注意

本机 `sqlcmd` 缺 `sqlcmd.rll`，**不可用**。用 PowerShell + `System.Data.SqlClient`
按 `GO` 分割逐批执行（已实测可行，见 `docs/04` §8）。

---

## 9. 禁止事项

- ❌ 改 M0 范围（收发两条线 + 库存域 + 基础报表），不要主动加拆托组托、IQC、报表大屏
- ❌ 引入 AutoMapper、MediatR、RabbitMQ、Kafka、Docker（一期）
- ❌ 用 `float` / `double` 存数量
- ❌ 启动时 `Database.Migrate()` 自动迁移（生产必须走审核过的脚本）
- ❌ 在 Controller / Endpoint 里写业务判断
- ❌ 合并三个库存 Writer 接口成一个大接口
- ❌ 跨域直接 `UPDATE` 对方的表
- ❌ 把 `DELETE` 当常规删除（单据一律状态置为 Cancelled，库存流水只增不改）

---

## 10. 真实性红线（重要）

- 项目文档、提交信息、注释中**不得出现**：公司名（华盛扬/HSY）、客户名、同事姓名
- 业务知识来自作者的实习经历（可讲），但**代码、表结构、架构均为本项目管理**，
  不得在任何材料中表述为"公司项目"或"参与开发的生产系统"
- 不要虚增数字（"2 个 PDA 页面"不能说成"多个模块"以上）

---

## 11. 文档索引

| 文件 | 内容 | 什么时候看 |
|---|---|---|
| `README.md` | 怎么跑、目录结构、常见问题 | 第一次上手 |
| `docs/01-业务梳理与模块划分.md` | 8 个业务域、业务规则、阶段划分 | 做业务功能前 |
| `docs/02-技术栈选型.md` | 选型理由、6 个课程级→生产级差别 | 改技术方案前 |
| `docs/03-代码结构与阅读指南.md` | 阅读顺序、核心类拆解、面试问答映射 | 讲解/写文档前 |
