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
| Playwright 浏览器 | `D:\01-DevEnv\playwright-browsers`（约 480 MB） | C 盘只剩 ~6 GB，默认路径 `%LOCALAPPDATA%\ms-playwright` 会写 C 盘。统一通过 `tools/run-e2e.ps1` 设置 `PLAYWRIGHT_BROWSERS_PATH`；官方 CDN 在本机拉不动，需 `PLAYWRIGHT_DOWNLOAD_HOST=https://cdn.npmmirror.com/binaries/playwright` |
| 解决方案文件 | **`Wms.slnx`**（.NET 10 新格式） | 写 `.sln` 会报"找不到解决方案" |
| 数据库 | SQL Server 2022 Developer，默认实例 `MSSQLSERVER` | 已运行，Windows 身份验证 |
| Redis | 已安装并运行 | **当前未使用**：库存一致性交给数据库，主链路与测试都不依赖 Redis |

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
| 复杂查询/报表 | 原生 SQL（`FromSql` 查 `vw_` 视图） | EF Core 翻译多表聚合 | 多表聚合翻译质量差；**未引入 Dapper** |
| 校验 | FluentValidation | DataAnnotations 做主校验 | 跨字段/条件校验表达不了 |
| 对象映射 | 手写 `record` 投影 | **AutoMapper** | 运行期才报错，改字段名易漏 |
| 日志 | 内置 `ILogger` + `BeginScope`（B6 补 TraceId） | 引入 Serilog | 结构化模板够用；TraceId 与 6 个动作的补法见 `docs/02` §2.8 |
| 认证 | JWT + RBAC 权限点 | Session / Cookie | 前后端分离 + 移动端 |
| 缓存 | **未使用**（Redis 已安装但未接入） | Redis 锁保护库存事务 | 库存一致性交给数据库；单号用 `NumberingRule` 原子取号 |
| 事务 | 同库共享 `DbTransaction`（`TransactionCoordinator`） | `EnableRetryOnFailure` + 显式事务 | **EF 的重试策略与用户发起的事务不兼容**：`SaveChanges` 检测到 `CurrentTransaction` 会直接抛 `does not support user-initiated transactions`。二者只能取一，本项目取事务原子性 |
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

# 2. 测试必须全绿（领域 + API，共 192）
D:\01-DevEnv\dotnet10\dotnet.exe test Wms.slnx --nologo
```

- 新增业务规则 → **必须**同步新增对应测试
- 改了架构约定 → **必须**同步更新 `docs/` 对应文档
- 交付时必须报告：改了哪些文件、编译结果、测试结果

---

## 7. 当前状态与健康基线

> **状态不在这里维护**：唯一来源是 `README.md` §0（阶段、验证基线、已交付、未交付）。
> 本节只保留"怎么验证"和"哪些地方是空的"，避免同一件事写两遍后走样。

### 7.1 健康基线（2026-11-30 全量复验）

```powershell
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx --nologo   # 0 警告 0 错误
D:\01-DevEnv\dotnet10\dotnet.exe test  Wms.slnx --nologo   # 192 通过 / 0 失败（领域 128 + API 64）

# 测试库：tools\create-test-db.ps1（DROP+CREATE+42 表+3 视图，10 个脚本共 132 批，约 8 秒）
#   · 脚本硬编码 WmsDb_Test，并有"必须等于 WmsDb_Test""不能等于 WmsDb"两道校验
#   · WmsApiFactory 第三道：连接串指向 Database=WmsDb 时直接抛异常，拒绝启动

# 后端验收：构建 + 领域测试 + 对账 + 报表
powershell -ExecutionPolicy Bypass -File tools\verify.ps1

# 前端 E2E：先释放 5173/5199（playwright.config.ts 是 reuseExistingServer=true）
tools\restart-and-e2e.cmd          # 单组：-Filter "u7"
# 本机若该脚本只起服务、不返回结果，直接在 web/ 下：
#   $env:PLAYWRIGHT_BROWSERS_PATH='D:\01-DevEnv\playwright-browsers'; npx playwright test
```

脚本开头会删掉小写的 `http_proxy` / `https_proxy`：Windows 环境名不分大小写，
`Start-Process` 构造字典时会抛"已添加项"，E2E 直接起不来。这段不要删。

禁止内联拼 `taskkill` / `Remove-Item` / `Start-Process` 的长命令 —— 会被判为危险命令，每次都要人工确认。

### 7.2 未交付与已知边界（与 README §0.4 同步）

- 库内移库 / 跨仓调拨 / 接收确认：`TransferAsync` / `ReceiveFromTransitAsync` 有实现，但**无端点、无测试、前端未接**；`TransferOrder` / `ShipmentOrder` / `ShipmentReceipt` 未映射。"方法在了"不等于"功能在"。
- `Zone.IsCounting` 只在盘点开始时置位，收发货与拣货都不校验，**静态盘点冻结不生效**。
- `Freeze/Unfreeze` 只有服务层方法；推荐货位只写入任务记录，无建议接口。
- 写幂等键只覆盖入库质检/上架；服务端分页只被前端物料列表使用。
- 每日对账与日结快照已由 `DailyMaintenanceWorker` 执行（B6 落地，规格见 `docs/02` §2.9）；
  但只有单实例串行幂等（`InventorySnapshot` 无唯一索引），多实例部署前必须先解决。

### 7.3 测试覆盖概况

API 64 条覆盖：鉴权与 403 分权、写入负向、入库全流程、质检回写、上架校验、按行扣减、
释放、发货校验、盘点盲盘/基准、并发提交、幂等、分页、单号、Outbox、审计、库区数据权限、
TraceId 回写与错误体 traceId、日志作用域、快照幂等、对账只告警、测试宿主不启动维护任务。
**未覆盖**：取消类动作、跨库区拆单、故障注入（进程崩溃留下孤儿占用）、报表在测试库上的口径。
分层与用例清单见 `docs/05-测试与数据管理.md`。

## 8. 架构约束与已定决策（含 M5 库存域硬约束）

> M1–M7 与 B1–B5 均已完成，**状态见 `README` §0**；本节只写"改代码时必须遵守的约束"，
> 不再维护模块进度表。设计与取舍见 `docs/07`。

**迁移策略已定（2026-11-17）**：EF 迁移只作模型快照，**永不 `database update`**；
建库与改表以 `docs/sql/*.sql` 为唯一事实来源。
理由：现有库是脚本建的、已有业务数据，`InitialCreate` 迁移在现有库上执行必然失败；
"用迁移重建库"则要重跑 `01-master.sql` 清空数据（见 §9 红线）。

### EF 映射约定（新域、新表照此办，不要另发明一套）



| 约定 | 为什么 |
|---|---|
| 每个域一个 `DbContext`，配置逐个 `ApplyConfiguration` 显式注册 | 扫全程序集会悄悄把别的域的配置装进来，域边界形同虚设 |
| 每个实体一个 `IEntityTypeConfiguration<T>` 文件 | 几百行挤一个文件，改一处要通读全篇 |
| `RowVersion` 一律 `.IsRowVersion()` | 数据库层防并发覆盖，与业务层校验构成两层防线 |
| 数量列 `.HasConversion(QuantityConverter.Instance).HasPrecision(18,4)` | 唯一转换点，精度与 `Quantity.Scale`、数据库列三者锁死 |
| **禁止在 LINQ/ORDER BY 里写 `x.Quantity.Value`** | `Quantity` 是值对象 + 值转换器，"属性里再取属性" EF 无法翻译成 SQL，编译通过但运行期抛错。投影里也别写，先物化再在内存里取 `.Value`。本坑已出现两次（查询投影、`OrderByDescending`） |
| 显式开事务一律走 `TransactionCoordinator`，不要自己 `BeginTransaction` | 连接串**已移除** `EnableRetryOnFailure`（它与用户自开事务互斥，见 §4）。需要跨上下文原子性时用协调器；单上下文内部由 Writer 自己包事务 |
| **布尔/数值列禁止 `.HasDefaultValue(...)`** | EF 靠 CLR 默认值判断"是否赋过值"，配了默认值后 `false` 会被当成未赋值而省略该列，DB 再套默认 `true` —— 想停用却存成启用，而且不报错 |
| 审计字段一律交给 `AuditSaveChangesInterceptor` | 42 张表上百个写入点，靠人记得填，漏掉的那处就是出事的那处 |
| 不实现 `IAuditable` 的表（如 `EmployeeZone`），列要 `.HasDefaultValueSql("SYSDATETIME()")` | 否则 EF 会插入 `0001-01-01` 覆盖数据库默认值 |

### M5 库存域硬约束（做到 M5 前必读；M4 落账同样受约束）

库存是整个系统唯一「错了没法靠重算弥补」的地方：账实不符时，你无法判断是哪个模块写错的。
以下十条是硬约束，**违反任何一条都要先停下来问作者**。

#### 1. 三个 Writer 各自的职责，不允许长成上帝接口

| 接口 | 只暴露这些方法（2026-11-30 按代码核对） | 调用方 |
|---|---|---|
| `IInboundStockWriter` | `ReceiveIn`（货进暂存位）、`Putaway`（暂存位→正式货位）、`Inspect`（待检→可用/拒收扣回）、`Concede`（让步接收回补）、`FreezeRejection`（拒收转冻结）、`Freeze`/`Unfreeze`、`Transfer`（库内移库）、`ReceiveFromTransit`（接收确认） | 入库域（`Transfer`/`ReceiveFromTransit`/`Freeze`/`Unfreeze` 目前无调用方） |
| `IOutboundStockWriter` | `Allocate`、`AllocateBatch`、`Release`、`ReleaseLine`、`EnsureScannable`、`IssueOut`、`ShipToTransit` | 出库域 |
| `IStocktakeStockWriter` | `Post`（按盘点差异调整，含期间变动口径） | 盘点域 |

新增业务时**往对应接口加方法**，不要加一个通用 `ChangeAsync(IInventoryChange)`。
理由：通用方法的参数会随时间膨胀成十几个字段，最后没人说得清它到底支持哪些场景，
而且每个域的调用方都能看到全部能力 —— 等于没有边界。

#### 2. 余额与流水必须同事务，流水要写变动前后快照

每次变动固定三步，必须在**同一事务 / 同一次 `SaveChangesAsync`** 完成：

```csharp
// 1. 改余额（条件更新，见第 3 条）
// 2. 插流水：BeforeOnHand / AfterOnHand 取变动前后的真实值
// 3. （需要通知下游时）写 OutboxMessage
```

数据库有 `CK_InventoryTransaction_Consistency CHECK (BeforeOnHand + QuantityDelta = AfterOnHand)` 兜底。
写错会直接抛异常 —— **这是故意的，不要为了让测试过去而放宽约束**。

#### 3. 并发扣减：禁止「先查再改」

```csharp
// ❌ 两个请求都读到 100，都写 70 —— 少扣 30，且不报任何错
var balance = await db.InventoryBalances.FindAsync(id);
balance.Decrease(qty);
await db.SaveChangesAsync();

// ✅ 条件更新：让数据库判断够不够，看受影响行数
var affected = await db.InventoryBalances
    .Where(b => b.Id == id && b.OnHand - b.Allocated - b.Frozen >= qty.Value)
    .ExecuteUpdateAsync(s => s.SetProperty(b => b.OnHand, b => b.OnHand - qty.Value), ct);

if (affected == 0)
    throw new DomainException($"库存不足：余额行 {id}，申请 {qty}。");
```

两层防线缺一不可：

| 层 | 机制 | 拦住什么 |
|---|---|---|
| 领域层 | `InventoryBalance.Allocate()` 校验可用量 | 逻辑错误（分配超过可用） |
| 数据库层 | 条件更新 / `RowVersion` 乐观并发 | 并发请求同时通过业务校验 |

只用领域层会超卖；只用数据库层，用户看到的是"并发冲突"，不知道自己其实是库存不够。

#### 4. 可用量永不落库，预留永不减 OnHand

`Available = OnHand - Allocated - Frozen`，查询时算。
任何"占用"只进 `Allocated`。

**把预留直接减 `OnHand` 是本项目明令禁止的写法** —— 后果是"库存查询"和"可用库存"两个页面
显示的数字对不上，业务方会天天问"我的货去哪了"。

#### 5. 流水只增不改，纠错用红冲

- 禁止 `UPDATE` / `DELETE` `InventoryTransaction`
- 记错了就插一条**反向流水**：`QuantityDelta` 取相反数，`Remark` 写「红冲 <原流水Id>」
- 理由：账错了要能查到"谁在什么时候改过"，物理改掉就永久失去线索

#### 6. 移库 / 发货必须写两条流水，不是改一个字段

| 场景 | 错误做法 | 正确做法 |
|---|---|---|
| 库内移库 | 改 `Balance.LocationId` | 源货位 `-qty` 一条 + 目标货位 `+qty` 一条 |
| 发货转在途 | 改 `Balance.WarehouseId` | 实际仓 `-qty` + 在途仓 `+qty`，同一事务 |
| 接收确认 | 在途仓直接减 | 在途仓 `-qty` + 收货仓 `+qty` |

理由：追溯时"这托货什么时候从 A 挪到 B"必须能从流水看出来。改字段等于抹掉历史。

#### 7. 在途仓不是真仓库

`Warehouse.IsVirtual = 1` 的仓：

- 不参与货位管理（`Location` 里没有它的货位）
- **报表统计必须排除**，否则"总库存"会把在途算两遍
- 库存查询默认过滤 `IsVirtual = 0`

#### 8. 对账 Job 只告警，不自动修

每天校验 `SUM(流水.QuantityDelta) == Balance.OnHand`。
对不上时：**记录差异 + 告警 + 保留现场**，绝不允许自动修改余额。
自动修等于销毁证据，而且修复逻辑本身可能就是错的。

**落在代码上**：`IInventoryReconciliation.ReconcileAsync` 是对账口径（`mismatches` 为 0 才算过）；
调度是 `DailyMaintenanceWorker` → `DailyMaintenanceRunner.RunOnceAsync`，每天过 `Maintenance:RunAtHour` 跑一次
（默认 2 点；测试宿主用 `Maintenance__Enabled=false` 关掉）。发现差异时只做两件事：
记 Error + 写一条 `AuditLog`（`EntityName='InventoryReconciliation'`，按日期去重），**不动余额**；
`AuditActionType` 受 `CK_AuditLog_ActionType` 限制只有 1..3，别想着加第 4 种。
手工触发仍可用：`GET /api/inventory/reconcile`。

#### 9. 必须写的四个测试（缺一个都不算完成）

| 测试 | 怎么测 | 通过标准 |
|---|---|---|
| 并发不超卖 | `Parallel.ForEachAsync` 并发 20 个扣减打同一余额，总量 100、每次扣 10 | 只有 10 个成功；最终 `OnHand = 0`、`Allocated = 0` |
| 事务回滚 | 扣减后人为抛异常 | 余额与流水都回到变动前 |
| 分配超可用量 | 可用 80，申请 100 | 抛 `DomainException`，余额一分不动 |
| 全链路对账 | 收货→上架→拣货→发货→接收跑一遍 | `SUM(流水) == 余额`，且逐笔能对上单据号 |

#### 10. 验收标准（M5 完成的唯一判据）

跑完一条真实链路后，用这条 SQL 证明它是对的：

```sql
SELECT b.Id, b.OnHand,
       ISNULL(SUM(t.QuantityDelta), 0) AS 流水累计,
       b.OnHand - ISNULL(SUM(t.QuantityDelta), 0) AS 差额
FROM dbo.InventoryBalance b
LEFT JOIN dbo.InventoryTransaction t ON t.BalanceId = b.Id
GROUP BY b.Id, b.OnHand
HAVING b.OnHand <> ISNULL(SUM(t.QuantityDelta), 0);
```

**返回 0 行才算通过。** 返回任何一行都是 bug，不是"数据问题"。

### EF 迁移策略（已决策，不再讨论）

数据库是脚本建的、42 张表已在。`migrations add InitialCreate` 会生成整套 `CREATE TABLE`，
在现有库上 `database update` 必然失败。

**结论：走 (a)** —— 迁移只当"模型快照"，**永不 `database update`**；建库与改表以 `docs/sql/*.sql` 为唯一事实来源。

放弃的 (b)「迁移为唯一事实来源」需要重跑 `01-master.sql` 清空数据，属于 §9 红线。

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

- ❌ **重跑 `docs/sql/01-master.sql`** —— 文件开头就是 `DROP DATABASE WmsDb`，跑一次数据全没。
  库已建好（42 张表 + 种子数据），要改结构请写增量脚本，不要重跑建库脚本
- ❌ **未经作者确认执行任何 DDL / DML 或 `.sql` 脚本** —— 只读查询（`SELECT`、`sys.*`）可以直接跑，写操作先问
- ❌ 对现有库执行 `dotnet ef database update`（迁移只作模型快照，见 §8）
- ❌ 改 M0 范围（收发两条线 + 库存域 + 基础报表），不要主动加拆托组托、IQC、报表大屏
- ❌ 引入 AutoMapper、MediatR、RabbitMQ、Kafka、Docker（一期）
- ❌ 用 `float` / `double` 存数量
- ❌ 启动时 `Database.Migrate()` 自动迁移（生产必须走审核过的脚本）
- ❌ 在 Controller / Endpoint 里写业务判断
- ❌ 合并三个库存 Writer 接口成一个大接口
- ❌ 跨域直接 `UPDATE` 对方的表
- ❌ **库存「先查再改」** —— 必须用条件更新或 `RowVersion`，否则并发超卖且不报错（§8 M5-3）
- ❌ **修改或删除 `InventoryTransaction`** —— 纠错只能插反向红冲流水（§8 M5-5）
- ❌ **把预留直接减 `OnHand`** —— 任何占用只进 `Allocated`，`Available` 永不落库（§8 M5-4）
- ❌ 把 `DELETE` 当常规删除（单据一律状态置为 Cancelled，库存流水只增不改）

---

## 10. 真实性红线（重要）

- 项目文档、提交信息、注释中**不得出现**：公司名（华盛扬/HSY）、客户名、同事姓名
- 业务知识来自作者的实习经历（可讲），但**代码、表结构、架构均为本项目管理**，
  不得在任何材料中表述为"公司项目"或"参与开发的生产系统"
- 不要虚增数字（"2 个 PDA 页面"不能说成"多个模块"以上）

---

## 11. 文档索引

> 状态只有一处：`README.md` §0。其它文档若与它冲突，以 README 为准。

| 文件 | 内容 | 什么时候看 |
|---|---|---|
| `README.md` | **项目状态（唯一来源）**、怎么跑、怎么验收、文档地图 | 第一次上手 |
| `docs/01-业务梳理与模块划分.md` | 8 个业务域、5 条主线、4 条业务规则、范围切分 | 做业务功能前 |
| `docs/02-技术栈选型.md` | 选型理由、6 个课程级→生产级差别、实际依赖 | 改技术方案前 |
| `docs/03-代码结构与阅读指南.md` | 阅读顺序、核心类拆解、按需求找代码、面试话术 | 讲解/写文档前 |
| `docs/04-数据库设计.md` | 42 张表、ER、约束、索引、容量 | 改表结构前 |
| `docs/05-测试与数据管理.md` | 测试分层、测试库隔离、测试数据、写入记录、遗留清理 | 写测试/怀疑数据来源 |
| `docs/07-关键设计决策.md` | 为什么这样设计（库存身份、三写入口、事务、并发、报表） | 被追问"为什么" |
| `docs/09-业务流程改造方案与验收标准.md` | **历史档案**：23 条缺陷、25 个场景方案、B1–B5 施工与验收 | 复盘改造过程 |
| `docs/10-项目检查记录.md` | 每次检查的方法、结果、处置、遗留 | 接手/交付前 |
| `docs/11-B6施工指令.md` | 日志 TraceId + 每日对账/快照的施工指令（含 7 条验收用例） | 执行 B6 时 |
| `docs/ui/DESIGN.md` | 视觉规范 | 改前端样式前 |
| `docs/sql/01~10` | 建库、种子、增量与权限脚本（01 会删库，只读不改） | 需要重建环境时 |
