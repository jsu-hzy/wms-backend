# WMS 仓库管理系统（后端）

制造业仓库管理系统，ASP.NET Core 10 + EF Core + SQL Server，前后端分离（Vue 3）。

**这份 README 是项目状态的唯一来源。** 其它文档只讲各自领域的事，不再各自维护一份"当前进度"；
每次检查的结论追加到 [`docs/10-项目检查记录.md`](docs/10-项目检查记录.md)。

---

## 0. 项目状态（2026-11-30）

### 0.1 阶段

| 范围 | 状态 | 说明 |
|---|---|---|
| M0 主干（收发两条线 + 库存 + 基础报表） | **已完成** | 一个人、一张要料单，能从收货跑到发货，账面全程可追溯 |
| M1 完整度（盘点、IQC、拒收、拆托组托、移库、Excel、效期…） | **部分完成** | 盘点 / IQC / 拒收 / 账外货 / 复盘已做；拆托组托、移库调拨、Excel、打印、效期预警、绩效报表未做 |
| M2 生产化（压测、审计、健康检查、容器、CI） | **部分完成** | 审计、健康检查、共享事务、Outbox 已做；容器化、CI、灰度回滚未做 |
| B1–B5 质量改造 | **已收口** | 23 条缺陷的修复与验收见 `docs/09` §10；未交付项见 0.4 |
| B6 横切补强（日志 TraceId + 每日对账/快照） | **已完成** | 规格见 `docs/02` §2.8/§2.9；施工与验收记录见 `docs/11` §9、`docs/10` §4 |

范围定义见 `docs/01` §6；里程碑与批次记录见 `docs/09` §10 与 `docs/10`。

### 0.2 验证基线（本机实测）

| 项 | 结果 |
|---|---|
| `dotnet build Wms.slnx` | 0 警告 0 错误 |
| `dotnet test Wms.slnx` | **192 通过 / 0 失败**（领域 128 + API 64） |
| 数据库 | `WmsDb`、`WmsDb_Test` 均 **42 张表 + 3 个视图** |
| 测试库重建 | `tools/create-test-db.ps1`：10 个脚本、132 批，约 8 秒 |
| `tools/verify.ps1` | ACCEPTANCE PASSED，对账 `mismatches=0`（组数随测试数据增长，判定口径是 0 差异） |
| E2E（Playwright） | **19 passed**（1.5 分钟） |

### 0.3 已交付能力

| 域 | 能力 |
|---|---|
| 主数据 | 物料、单位与换算、往来单位、仓库、库区、货位、员工与库区绑定；增改停用与查询 |
| 身份权限 | JWT 登录、RBAC、9 个动作级权限点、操作人取自令牌、生产拒绝默认密钥 |
| 入库 | 建单（单号可留空）→ 点收 → 质检（合格转可用 / 不合格开拒收单）→ 上架；让步接收、拒收转冻结 |
| 库存 | 余额与流水、分配/释放、条件更新防超卖、对账、每日日结快照（盘点开始时也写一份） |
| 出库 | 要料单 → 分配 → 拣货任务 → 领取/扫码/提交 → 发货转在途；扫码成功与失败都落库 |
| 盘点 | 计划 → 快照 → 实盘 → 复盘 → 账外货 → 过账；盲盘服务端脱敏 |
| 平台 | 同库共享事务、写幂等键（入库两动作）、Outbox 后台投递、审计日志、分页契约、单号规则、请求级 TraceId（响应头 + 错误体）、6 个业务动作结构化日志、每日对账与快照（差异只告警，不自动修余额） |
| 前端 | 登录、主数据六类、收货单与详情、要料单、拣货、盘点、库存看板；E2E 19 条 |

### 0.4 未交付（不得表述为"已实现"）

| 项 | 现状 |
|---|---|
| 库内移库 / 跨仓调拨 / 接收确认 | 库存写入口有方法，**无端点、无测试、前端未接**；`TransferOrder`/`ShipmentOrder` 表未映射 |
| 静态盘点冻结 | `Zone.IsCounting` 只置位，收发货与拣货都不校验，**冻结不生效** |
| 冻结 / 解冻接口 | `Freeze/Unfreeze` 只有服务层方法，无对外端点（拒收转冻结有端点） |
| 推荐货位 | 只写入上架任务记录，**无建议接口**，目标货位仍由客户端指定 |
| 仓库级收货暂存位配置 | `DefaultReceivingLocationId` 未落地，收货位按库区自动选 |
| 分页前端接入 | 服务端分页已支持，前端仅物料列表分页；收货/要料/任务列表数据涨到上限会静默截断 |

---

## 1. 接手前先读什么

项目里有一份 **`AGENTS.md`**，是给 AI 编码助手的契约（环境规则、架构铁律、技术选型、禁止事项）。
**接手时第一句话就让它读这个文件**：

```
先读 E:\04-Projects\WmsBackend\AGENTS.md，然后按 README 的状态和 docs/10 的检查记录继续。
```

不读它会怎样：接手方会按通用习惯用 AutoMapper、把业务写在 Controller 里、为"跑通"降 TargetFramework ——
这些都是本项目已经明确排除的方案。

---

## 2. 环境要求

| 项 | 本机情况 | 说明 |
|---|---|---|
| .NET SDK | `10.0.404`，装在 `D:\01-DevEnv\dotnet10` | **不在 C 盘**，所有命令用完整路径 |
| SQL Server | 2022 Developer，默认实例 | 已运行，Windows 身份验证 |
| Redis | 已安装并运行 | **当前未使用**，主链路不依赖 |
| Node.js | v22 | 前端构建与 E2E |

> 裸写 `dotnet` 命中机器级 PATH 的 `C:\Program Files\dotnet`（9.0.302），而 `global.json` 锁 10.0.404，
> 必然报"找不到 SDK"。**一律用完整路径** `D:\01-DevEnv\dotnet10\dotnet.exe`，不要设 `DOTNET_ROOT`。

---

## 3. 跑起来

### 3.1 后端

```powershell
cd E:\04-Projects\WmsBackend
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx
D:\01-DevEnv\dotnet10\dotnet.exe run --project src\Wms.Api --urls http://127.0.0.1:5199
```

健康检查：`http://127.0.0.1:5199/health` → `{"status":"ok",...}`。

### 3.2 前端

```powershell
cd E:\04-Projects\WmsBackend\web
npm install
npm run dev -- --port 5173 --host 127.0.0.1
```

浏览器打开 `http://127.0.0.1:5173`，用 `admin / Admin@12345` 登录。
开发期 `/api` 由 Vite 代理到 `127.0.0.1:5199`，前端代码里不出现后端地址。

前端约定（颜色令牌、数量列、422 就地报错、权限只做显隐）见 `docs/03` §八、§九；
视觉规范见 `docs/ui/DESIGN.md`。

---

## 4. 测试与验收

```powershell
# 后端全量测试（必须先 build）
D:\01-DevEnv\dotnet10\dotnet.exe test Wms.slnx --nologo

# 一条命令跑完后端验收：构建 + 领域测试 + 对账 + 报表
powershell -ExecutionPolicy Bypass -File tools\verify.ps1

# 重建测试库（DROP + 10 个脚本，约 8 秒）
powershell -ExecutionPolicy Bypass -File tools\create-test-db.ps1

# 前端 E2E（先确保 5173/5199 没被旧进程占用）
cd web
$env:PLAYWRIGHT_BROWSERS_PATH = 'D:\01-DevEnv\playwright-browsers'
npx playwright test
```

基线：**192 通过 / 0 失败**（领域 128 + API 64），**19 E2E passed**，对账 `mismatches=0`。
API 测试固定连 `WmsDb_Test`，工厂会核对数据库名，连错库直接拒绝启动。

测试分层、测试数据约定、每批验收锚点见 [`docs/05-测试与数据管理.md`](docs/05-测试与数据管理.md)。

---

## 5. 数据库

两个库当前均为 **42 张表 + 3 个报表视图**。脚本按编号执行：

| 脚本 | 内容 |
|---|---|
| `01-master.sql` | 主数据、身份权限、单号规则 |
| `02-inventory.sql` | 标签、余额、流水、Outbox、审计 |
| `03-inbound.sql` | 收货、质检、拒收、上架任务 |
| `04-outbound.sql` | 要料、拣货、扫码、发货、在途接收 |
| `05-stocktaking.sql` | 盘点计划、任务、明细、移库 |
| `06-seed.sql` | 基础种子数据与 `admin` 账号 |
| `07-report-views.sql` | 库存看板与报表视图 |
| `08-remediation.sql` | 改造增量：合格/不合格列、幂等表、`IsCounting` 等 |
| `09-permissions.sql` | 按动作拆分的权限点与 ADMIN 授权 |
| `10-bind-employee.sql` | 演示账号与员工绑定 |

> `01-master.sql` 会删除并重建目标库（库名由 `$(DbName)` 占位），仅限开发/测试环境。
> 本机 `sqlcmd` 缺 `sqlcmd.rll`，改用 PowerShell `Invoke-Sqlcmd` 或 `create-test-db.ps1`。
> 表结构与约束的说明见 `docs/04`；**改表必须写增量脚本，不要改已有脚本**。

---

## 6. 目录结构

```
WmsBackend/
├─ docs/                                文档（索引见 §7）
│  └─ sql/                              01–10 建库、增量、权限脚本
├─ src/
│  ├─ Wms.Domain/                       纯 C# 领域层（不依赖 EF/ASP.NET）
│  ├─ Wms.Contracts/                    DTO 与请求/响应契约
│  ├─ Wms.Application/                  用例接口、校验器、应用层抽象
│  ├─ Wms.Infrastructure/               EF Core、查询、事务、Outbox、审计、库存写入口
│  └─ Wms.Api/                          端点、认证授权、中间件、后台投递器
├─ tests/
│  ├─ Wms.Domain.Tests/                 领域测试 128
│  └─ Wms.Api.Tests/                    API 集成测试 57（跑 WmsDb_Test）
├─ web/                                 Vue 3 前端与 Playwright E2E
├─ tools/                               verify / create-test-db / run-e2e 等脚本
├─ AGENTS.md                            给 AI 的交接契约
└─ global.json                          锁定 SDK 10.0.404
```

---

## 7. 文档地图

| 文档 | 讲什么 | 什么时候看 |
|---|---|---|
| `README.md` | **项目状态（唯一来源）**、怎么跑、怎么验收、文档索引 | 第一次上手 |
| `AGENTS.md` | 给 AI 的契约：环境、架构铁律、技术选型、禁止事项 | 让 AI 接手前 |
| `docs/01-业务梳理与模块划分.md` | 业务范围、8 个域、5 条主线、4 条业务规则 | 改业务逻辑前 |
| `docs/02-技术栈选型.md` | 选型理由、6 个"课程级→生产级"差别、实际依赖 | 改技术方案前 |
| `docs/03-代码结构与阅读指南.md` | 阅读顺序、核心类拆解、按需求找代码、面试话术 | 读代码/准备讲解 |
| `docs/04-数据库设计.md` | 42 张表、ER、约束、索引、容量 | 改表结构前 |
| `docs/05-测试与数据管理.md` | 测试分层、测试库、测试数据、写入记录、遗留清理 | 写测试/怀疑数据来源 |
| `docs/07-关键设计决策.md` | 为什么这样设计（库存身份、三写入口、事务、并发、报表） | 被追问"为什么" |
| `docs/09-业务流程改造方案与验收标准.md` | **历史档案**：23 条缺陷、25 个场景方案、B1–B5 施工与验收 | 复盘改造过程 |
| `docs/10-项目检查记录.md` | 每次项目检查的时间、方法、结果、遗留 | 接手/交付前 |
| `docs/11-B6施工指令.md` | B6 施工指令与验收记录（日志 TraceId + 每日对账/快照） | 复盘这一批怎么做的 |
| `docs/ui/DESIGN.md` | 视觉规范（颜色、间距、表格密度） | 改前端样式前 |

> 命名规则：`01`–`09` 是主题文档，`10` 是检查记录，`11` 是一次性施工指令；不再新增按日期命名的文档。
> `06`（遗留数据）与 `08`（测试隔离）已并入 `05`，编号保留不复用，避免旧链接指错地方。
> `11` 是**一次性施工指令**：B6 完成后把结果填进它的 §9，再由人决定归档或删除；它不承担状态职责。

---

## 8. 常见问题

**Q：`dotnet` 报找不到 SDK 10？**
用了 C 盘那个。改成完整路径 `D:\01-DevEnv\dotnet10\dotnet.exe`。

**Q：`dotnet build` 报找不到项目？**
解决方案是 `Wms.slnx`（.NET 10 新格式），不是 `Wms.sln`。

**Q：`sqlcmd` 报 `Failed to load resource file SQLCMD.rll`？**
本机安装不完整。用 `Invoke-Sqlcmd` 或 `tools/create-test-db.ps1`。

**Q：E2E 起不来 / 没有输出？**
先确认 5173、5199 没被旧进程占用，再在 `web/` 下直接 `npx playwright test`（设 `PLAYWRIGHT_BROWSERS_PATH`）。
`restart-and-e2e.cmd` 的隐藏子进程在本机偶发不返回，与本项目代码无关。

**Q：测试会不会写脏开发库？**
不会。API 测试固定连 `WmsDb_Test`，工厂核对库名，连错直接失败。
