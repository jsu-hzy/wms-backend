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
| **M1 基础设施 + 主数据映射** | 主数据域 9 张表：实体 + 每表一个 `IEntityTypeConfiguration` + `MasterDataDbContext` + 审计拦截器 + `Quantity` 值转换；`/health/db` 在真实库上读通（units 4 / materials 3 / warehouses 2 / zones 5 / locations 6） |
| **M2 主数据域（读 + 写，已完成）** | 9 张表全覆盖：Unit / Material / **UnitConversion** / Warehouse / Zone / Location / Partner / Employee / EmployeeZone。读：7 组 DTO + 6 个查询接口 + EF 实现 + 8 个 GET 端点；写：领域工厂 + `Update/Activate/Deactivate` + 11 个 FluentValidation 校验器 + 5 个命令实现 + 17 个 POST/PUT/PATCH/DELETE 端点；`ValidationFailedException` → 422 带字段级 errors；测试 19 → **55** 个 |
| **M4 入库域（已完成）** | 收货单聚合 + 行三段状态机；收单/行/上架任务三表映射（`InboundDbContext`，**无库存 DbSet**）；建单/列表/详情/点收/开检/质检/上架/取消 8 个端点；上架经 `IInboundStockWriter` 写两条流水 |
| **M5 库存域（已完成）** | `Label` / `InventoryBalance`（以 LabelId 为身份）/ `InventoryTransaction`（只增不改）/ `InventoryAllocation` 四表；三数量口径 `Available = OnHand - Allocated - Frozen`；`IInboundStockWriter` + `IOutboundStockWriter` + `IStocktakeStockWriter` 三个写入口；对账 `GET /api/inventory/reconcile`（实测 0 差异）；余额明细 `GET /api/inventory/balances` |
| **M6 出库域（已完成）** | 要料单 + 行、`PickTask`；分配（FIFO、批量单事务）/ 释放 / 孤儿占用巡检 / 拣货领取·开始·扫码·提交 / 发货转在途虚仓；**并发压测**：两个请求各要 100（可用 178）→ 一 201 一 422，不超卖 |
| **M7 盘点 + 报表（已完成）** | 盘点单三表落库：`StocktakePlan` / `StocktakeTask` / `StocktakeLine`（**账面快照不可变**，`VarianceQuantity` 由数据库计算列生成）；用例：建计划按库区拆任务打快照 → 开始 → 录实盘 → 过账（走 `IStocktakeStockWriter`，幂等）；规则：未录完不能完成、已过账不能再改、进行中不能取消；三个 `vw_` 报表视图 + 只查视图的报表接口；前端：盘点计划列表 + 盘点单详情（盲盘隐藏账面数）。E2E `u7` 覆盖建计划→录数→过账→对账 0 |
| **唯一允许物理删除的主数据** | `UnitConversion`（换算规则）：该表没有 `IsActive` 列，而错的换算率会污染之后所有换算，必须能彻底移除。其它主数据一律停用代替删除 |
| **M3 身份权限（已完成）** | RBAC 五表实体与 `IdentityDbContext`；PBKDF2-SHA256（10 万次迭代、固定时间比较）；JWT 签发与校验（HS256）；`/api/auth/login`、`/api/auth/me`；主数据接口要求登录，写操作要求 `masterdata.write`；`ICurrentUserProvider` 换成读 HttpContext，**审计字段已记录真实登录名**；测试 55 → **61** 个 |

**健康基线（2026-11-21 全量回归复验，交接时对照）**

```powershell
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx --nologo   # 0 警告 0 错误
D:\01-DevEnv\dotnet10\dotnet.exe test  Wms.slnx --nologo   # 通过 176 / 失败 0 / 跳过 0（领域 128 + API 48）

# API 集成测试跑在独立测试库 WmsDb_Test 上，不碰开发库 WmsDb
# 首次或想重置：tools\create-test-db.ps1（DROP+CREATE+41 表+3 视图，约 7 秒）
#   · 脚本里库名硬编码为 WmsDb_Test，并有"必须等于 WmsDb_Test""不能等于 WmsDb"两道校验
#   · WmsApiFactory 还有最后一道：连接串指向 Database=WmsDb 时直接抛异常，拒绝启动
# 所以"测试把开发库写脏"这条路已经堵死，不需要再靠人工检查。

# 一条命令跑完后端验收：构建 + 测试 + 对账 + 报表
powershell -ExecutionPolicy Bypass -File tools\verify.ps1

# 前端：构建 + 18 条 E2E（自动起停前后端）
cd web; npm run build
cd ..

# E2E 唯一入口：先释放 5173/5199 再跑
# （playwright.config.ts 里 reuseExistingServer=true，不杀旧进程就会测到旧代码）
tools\restart-and-e2e.cmd
# 只跑某组用例：tools\restart-and-e2e.cmd -Filter "u7"

# 2026-11-28 本机实测：restart-and-e2e.cmd 的隐藏子进程偶发
# npm "Could not determine Node.js install directory"。遇到时不要全局装 Node/npm，
# 直接在 web 目录执行 `npx playwright test`，并设 PLAYWRIGHT_BROWSERS_PATH
# = D:\01-DevEnv\playwright-browsers（与 tools/run-e2e.ps1 一致）。

# 脚本开头会删掉小写的 http_proxy / https_proxy：
# 代理软件同时导出了大小写两套，Windows 环境名不分大小写，
# Start-Process（PS 5.1）构造字典时会抛"已添加项"，E2E 直接起不来。
# 这段清理不要删，删了 E2E 会在"回归 1/4"处静默中断。

# 禁止内联拼 taskkill / Remove-Item / Start-Process 的长命令：
# 那串会被 CodeBuddy 判为危险命令，每次都要人工点确认。
```

### 当前空着的（有意为之）

- `Wms.Api.Tests`：**共 48 条，全部跑在 `WmsDb_Test` 上**（用 `tools/create-test-db.ps1` 重建，约 7 秒）。分十三组：
  - 11 条鉴权与校验（原 4 条 401/403/404/422 + B4-c 7 条动作分权 403）；
  - 6 条写入路径负向（重复物料编码、更新/停用目标不存在、库区仓库外键缺失、货位库区外键缺失、员工绑定不存在库区），断言 422 且相关表行数不变；
  - **5 条写入成功路径**：建物料 201 + 列表可查字段一致、更新 204 + 再查已生效、建收货单 201 + 详情待收、**入库全流程（建单→点收→质检→上架）断言库存净增 = 收货量**、**并发两请求各 100（可用 178）断言一 201 一 422 且占用 ≤ 现存**；
  - **4 条质检回写**（B3-a）：部分合格 8/2 → 可用 8 / 待检 0 + 流水 `InspectionPass×2`+`RejectOut×1` + 拒收单 1 张 + 对账 0；合格量决定可分配量（要 9 拒、要 8 成）；全不合格余额清零且拒收单不可重复处置；数量不等 / 免检物料质检 / 重复提交均 422；
  - **4 条上架**（B3-b）：部分合格只上架合格量且暂存位清零、未质检上架 422 且库存一分不动、容量不足 / 禁止混放均 422、重复上架 422；
  - **2 条拣货按行扣减**（B3-c）：多行单先拣第 2 行仍各扣各的物料（A 扣 5 / B 扣 4，流水不串）、重复提交 422 且库存不变；
  - **2 条释放**（B3-d）：拣货中释放 422 且其他行占用原样保留（不再"先放库存后报错"）、部分消耗后释放只回退未消耗的 3 件；
  - **3 条校验前置**（B3-e）：扫错物料标签 422 且不累加已拣数、部分拣 6/10 后分配归零可用恢复 4、未到待发货即发货 422 且库存不动；
  - **2 条盘点**（B3-f）：裸过账接口 404（只能走盘点单）、盲盘详情 `bookQuantity`/`varianceQuantity` 均为 null 而非盲盘照常返回；
  - **1 条盘点基准**（B3-g）：快照 10 → 实盘 8 → 盘后出库 3 → 过账得 5（旧口径会抹平出库得到 8）；
  - **1 条并发提交**（B3-h）：两个请求同时提交同一拣货任务 → 恰好一个成功、库存只扣一次、任务与单据状态一致；
  - **2 条平台约束**（B4-a）：无 `inventory.adjust` 调盘点写接口 403；并发建同号计划不出现 500 且恰好一个 201；
  - **1 条身份约束**（B4-b）：令牌无 `employee_id` 领取任务 → 422 且任务仍待领取（操作人不再由客户端传）；
  - **7 条权限分权**（B4-c）：仅有 `inbound.receive` 做质检/拒收/上架 → 403；仅有 `outbound.pick.claim` 做扫码/提交 → 403；有领取+提交仍不能发货 → 403。
  仍未覆盖：删除/取消类动作、跨库区拣货拆单、报表与对账在测试库上的口径、以及"进程崩溃留下孤儿占用"这类故障注入。这部分仍由 `tools/verify.ps1` + `web/tests/e2e` 间接兜底。
- 发货单 / 接收确认（`ShipmentOrder` / `ShipmentReceipt` 表已建未接）：出库目前止于"转在途仓"，对方接收后如何落账属于跨组织场景，未在 M0 范围

> 现状补充（2026-11-21）：**主数据前端已全部完成**——物料 / 往来单位 / 仓库 / 库区 / 货位 / 员工 六类均可新增-编辑-停用，E2E `u8`~`u12` 覆盖。这一行留在本节只为交接对照，它已不是缺口。

---

## 8. 后续模块排期

M1 ～ M7 与前端 U1 ～ U6 **全部完成**（2026-11-20）。下面是实际交付与验收证据：

| 模块 | 交付 | 验收证据 |
|---|---|---|
| M4 入库域 ✅ | 收货 → 质检 → 上架，库存经 `IInboundStockWriter` 落账 | E2E `u6-inbound-flow`：点收→质检→上架，单据自动完成，总存量净增 = 收货量 |
| M5 库存域 ✅ | 三数量口径、三写入口、分配记录、对账 | `verify.ps1` 对账 0 差异（余额合计 = 流水合计） |
| M6 出库域 ✅ | 要料 → 分配 → 拣货 → 发货转在途 | 并发压测一 201 一 422；E2E `u3` 证明提交后库存真扣减 |
| M7 盘点 + 报表 ✅ | 盘点过账 + 三个 `vw_` 报表视图 | E2E `u7`：盘亏过账后对账仍为 0 |
| 前端 U1 ～ U6 ✅ | 登录/布局/主数据/收货单+建单/拣货/要料单+建单/盘点/看板 | 12 条 E2E 全绿（后扩至 17 条）；主 chunk 215 KB（按需引入后） |

设计与取舍的来龙去脉见 `docs/07-关键设计决策.md`。

| 模块 | 内容 | 验收 |
|---|---|---|

**迁移策略已定（2026-11-17）**：走方案 (a) ——
EF 迁移只作模型快照，**永不 `database update`**；建库与改表仍以 `docs/sql/*.sql` 为唯一事实来源。
理由：现有库是脚本建的、已有业务数据，`InitialCreate` 迁移在现有库上执行必然失败，
而"用迁移重建库"意味着重跑 `01-master.sql` 清空数据（见 §9 红线）。

### M1 落地的 EF 映射约定（后续四个域照此办，不要另发明一套）

| 约定 | 为什么 |
|---|---|
| 每个域一个 `DbContext`，配置逐个 `ApplyConfiguration` 显式注册 | 扫全程序集会悄悄把别的域的配置装进来，域边界形同虚设 |
| 每个实体一个 `IEntityTypeConfiguration<T>` 文件 | 几百行挤一个文件，改一处要通读全篇 |
| `RowVersion` 一律 `.IsRowVersion()` | 数据库层防并发覆盖，与业务层校验构成两层防线 |
| 数量列 `.HasConversion(QuantityConverter.Instance).HasPrecision(18,4)` | 唯一转换点，精度与 `Quantity.Scale`、数据库列三者锁死 |
| **禁止在 LINQ/ORDER BY 里写 `x.Quantity.Value`** | `Quantity` 是值对象 + 值转换器，"属性里再取属性" EF 无法翻译成 SQL，编译通过但运行期抛错。投影里也别写，先物化再在内存里取 `.Value`。本坑已出现两次（查询投影、`OrderByDescending`） |
| 显式开事务时必须包在 `Database.CreateExecutionStrategy()` 里 | 连接串开了 `EnableRetryOnFailure`，重试策略不支持用户自开事务，否则运行期抛 `does not support user-initiated transactions` |
| **布尔/数值列禁止 `.HasDefaultValue(...)`** | EF 靠 CLR 默认值判断"是否赋过值"，配了默认值后 `false` 会被当成未赋值而省略该列，DB 再套默认 `true` —— 想停用却存成启用，而且不报错 |
| 审计字段一律交给 `AuditSaveChangesInterceptor` | 41 张表上百个写入点，靠人记得填，漏掉的那处就是出事的那处 |
| 不实现 `IAuditable` 的表（如 `EmployeeZone`），列要 `.HasDefaultValueSql("SYSDATETIME()")` | 否则 EF 会插入 `0001-01-01` 覆盖数据库默认值 |

### M5 库存域硬约束（做到 M5 前必读；M4 落账同样受约束）

库存是整个系统唯一「错了没法靠重算弥补」的地方：账实不符时，你无法判断是哪个模块写错的。
以下十条是硬约束，**违反任何一条都要先停下来问作者**。

#### 1. 三个 Writer 各自的职责，不允许长成上帝接口

| 接口 | 只暴露这些方法 | 调用方 |
|---|---|---|
| `IInboundStockWriter` | `Receive`（货进暂存位）、`Putaway`（暂存位→正式货位）、`InspectionRelease`（待检→可用）、`Reject`（拒收扣回） | 入库域 |
| `IOutboundStockWriter` | `Allocate`、`Release`、`IssueOut`、`ShipToTransit`、`ReceiveFromTransit` | 出库域 |
| `IStocktakeStockWriter` | `Freeze`、`Adjust`、`Unfreeze` | 盘点域 |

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

数据库是脚本建的、41 张表已在。`migrations add InitialCreate` 会生成整套 `CREATE TABLE`，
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
  库已建好（41 张表 + 种子数据），要改结构请写增量脚本，不要重跑建库脚本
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

| 文件 | 内容 | 什么时候看 |
|---|---|---|
| `README.md` | 怎么跑、目录结构、常见问题 | 第一次上手 |
| `docs/01-业务梳理与模块划分.md` | 8 个业务域、业务规则、阶段划分 | 做业务功能前 |
| `docs/02-技术栈选型.md` | 选型理由、6 个课程级→生产级差别 | 改技术方案前 |
| `docs/03-代码结构与阅读指南.md` | 阅读顺序、核心类拆解、面试问答映射 | 讲解/写文档前 |
| `docs/04-数据库设计.md` | 41 张表清单、ER 图、索引、容量规划、决策记录 | 改表结构前 |
| `docs/05-测试写入记录.md` | 对开发库做过的每次写操作（谁/何时/改了哪条） | 怀疑数据来源时 |
| `docs/sql/01~06` | 建库与种子数据脚本（01 会删库，只读不改） | 需要重建环境时 |
