# WMS 仓库管理系统（后端）

制造业仓库管理系统，ASP.NET Core 10 + EF Core + SQL Server，前后端分离。

**当前进度**：B1–B5 已完成并收口。主数据、认证授权、入库、库存、出库、盘点、报表、前端作业页与平台能力均已落地。

**最近一次全量验收（2026-11-29）**：

| 项 | 结果 |
|---|---|
| `dotnet build` | 0 警告 0 错误 |
| `dotnet test` | 185 通过 / 0 失败（领域 128 + API 57） |
| `tools/verify.ps1` | ACCEPTANCE PASSED，对账 155 组 0 差异（1263 = 1263） |
| E2E | 19 passed |

---

## 零、用 AI 助手接手前（重要）

项目里有一份 **`AGENTS.md`**，是给 AI 编码助手的交接契约，包含环境规则、架构铁律、
技术选型、代码规范、禁止事项。

**接手时第一句话就让它读这个文件**，例如：

```
先读 E:\04-Projects\WmsBackend\AGENTS.md，然后告诉我当前进度和下一步该做什么
```

不读它的后果很具体：接手方会按通用习惯用 AutoMapper、把业务写在 Controller 里、
或者为了"跑通"去降 `TargetFramework` —— 这些都是已经明确排除的方案。

交接三件套状态：

| 项 | 状态 |
|---|---|
| 版本控制 | 已 `git init`，持续提交，改坏了能回滚 |
| 环境 | .NET 10 在 `D:\01-DevEnv\dotnet10`，命令必须写完整路径 |
| 契约 | `AGENTS.md`（给 AI）+ `docs/03`（给人）+ `docs/09`（流程改造与验收） |

---

## 一、环境要求

| 项 | 本机情况 | 说明 |
|---|---|---|
| .NET SDK | `10.0.404`，装在 `D:\01-DevEnv\dotnet10` | **不在 C 盘**，所有命令用完整路径 |
| SQL Server | 2022 Developer，默认实例 | 已运行，Windows 身份验证 |
| Redis | 已安装并运行 | 当前主链路未依赖 |
| Node.js | v22 | 前端构建与 E2E |

> 注意：虽然用户 PATH 里加过 `D:\01-DevEnv\dotnet10`，但机器级 PATH 里的
> `C:\Program Files\dotnet` 会先命中，裸写 `dotnet` 实际是 9.0.302。
> **一律使用完整路径** `D:\01-DevEnv\dotnet10\dotnet.exe`，不要设 `DOTNET_ROOT`。

---

## 二、跑起来

### 1. 启动后端

```powershell
cd E:\04-Projects\WmsBackend

D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx

D:\01-DevEnv\dotnet10\dotnet.exe run --project src\Wms.Api --urls http://127.0.0.1:5199
```

健康检查：

```text
http://127.0.0.1:5199/health
```

应返回 `{"status":"ok","service":"Wms.Api",...}`。

本地种子账号：`admin / Admin@12345`。

受限员工测试账号：`zz_picker / Picker@12345`（只能看/领取 `Z-B` 库区的任务，用于权限测试）。

### 2. 启动前端

```powershell
cd E:\04-Projects\WmsBackend\web
npm run dev -- --port 5173 --host 127.0.0.1
```

浏览器打开 `http://127.0.0.1:5173`，用 `admin / Admin@12345` 登录。

---

## 三、跑测试与验收

### 后端全量测试

```powershell
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx --nologo

D:\01-DevEnv\dotnet10\dotnet.exe test Wms.slnx --nologo
```

基线：**185 通过 / 0 失败**（领域 128 + API 57）。

API 测试跑在独立测试库 `WmsDb_Test`，不会写开发库 `WmsDb`。
测试工厂启动时会核对 `DB_NAME()`，连错库直接拒绝启动。

### 后端验收（构建 + 领域测试 + 对账 + 报表）

```powershell
powershell -ExecutionPolicy Bypass -File tools\verify.ps1
```

基线输出包含：

```text
=== ACCEPTANCE PASSED ===
reconcile: groups=155 mismatches=0 ...
```

### 前端构建与 E2E

```powershell
cd E:\04-Projects\WmsBackend\web
npm run build

$env:PLAYWRIGHT_BROWSERS_PATH = 'D:\01-DevEnv\playwright-browsers'
$env:PLAYWRIGHT_DOWNLOAD_HOST = 'https://cdn.npmmirror.com/binaries/playwright'
npx playwright test
```

基线：**19 passed**。

> 本机 `tools/restart-and-e2e.cmd` 的隐藏子进程可能触发
> `Could not determine Node.js install directory`，此时直接执行上面的
> `npx playwright test` 即可，与本项目代码无关。

---

## 四、数据库

开发库 `WmsDb` 与测试库 `WmsDb_Test` 当前均为 **42 张表 + 3 个报表视图**。

`docs/sql/` 下脚本按编号执行：

| 脚本 | 内容 |
|---|---|
| `01-master.sql` | 主数据、身份权限、单号规则等基础表 |
| `02-inventory.sql` | 标签、余额、流水、Outbox、审计等库存域表 |
| `03-inbound.sql` | 收货、质检、拒收、上架任务 |
| `04-outbound.sql` | 要料、拣货、扫码、发货、在途接收 |
| `05-stocktaking.sql` | 盘点计划、任务、明细、移库 |
| `06-seed.sql` | 基础种子数据与 `admin` 账号 |
| `07-report-views.sql` | 库存看板与报表视图 |
| `08-remediation.sql` | 改造期增量：合格/不合格列、库区盘点冻结、幂等键表等 |
| `09-permissions.sql` | 按动作拆分的权限点与 ADMIN 授权 |
| `10-bind-employee.sql` | 演示账号与员工绑定 |

> `01-master.sql` 会删库重建，仅限开发环境。
> 本机 `sqlcmd` 缺 `sqlcmd.rll`，可能报 `Failed to load resource file`；
> 可改用 PowerShell 的 `Invoke-Sqlcmd`，或按 `docs/04-数据库设计.md` §8 的方式执行。

重建测试库：

```powershell
powershell -ExecutionPolicy Bypass -File tools\create-test-db.ps1
```

---

## 五、当前已实现

| 域 | 能力 |
|---|---|
| 主数据 | 物料、单位、往来单位、仓库、库区、货位、员工、员工库区绑定；增改停用与查询 |
| 身份权限 | JWT 登录、RBAC、按动作拆分权限点、操作人取自令牌、生产环境拒绝默认密钥 |
| 入库 | 建收货单 → 点收 → 质检 → 合格转可用 / 不合格开拒收单 → 上架；推荐货位、让步接收、拒收转冻结 |
| 库存 | 余额与流水、冻结/解冻、移库、在途接收、对账、库存日结快照 |
| 出库 | 要料单 → 分配 → 拣货任务 → 领取/扫码/提交 → 发货转在途 → 接收确认；扫码记录成功与失败 |
| 盘点 | 盘点计划 → 快照 → 实盘 → 复盘 → 账外货 → 过账；静态盘点冻结库区 |
| 平台 | 共享事务、`(Action, SourceNo, SourceLineNo)` 幂等键、Outbox 后台投递、审计日志、统一分页契约、单号规则 |
| 前端 | 登录、主数据六类页面、收货单与详情、要料单、拣货、盘点、库存看板；E2E 19 条 |

---

## 六、目录结构

```
WmsBackend/
├─ docs/
│  ├─ 03-代码结构与阅读指南.md          ← 先看这个再看代码
│  ├─ 04-数据库设计.md
│  ├─ 09-业务流程改造方案与验收标准.md  ← 改造项、验收锚点、最终结果
│  └─ sql/                              01–10 建库与增量脚本
├─ src/
│  ├─ Wms.Domain/                       纯 C# 领域层
│  │  ├─ Common/                        Entity、AggregateRoot、Quantity、Outbox、幂等键
│  │  ├─ MasterData/                    物料、仓库、库区、货位、员工
│  │  ├─ Inbound/                       收货、质检、拒收、上架任务
│  │  ├─ Inventory/                     余额、流水、快照、审计
│  │  ├─ Outbound/                      要料、拣货任务、扫码记录、领域事件
│  │  └─ Stocktake/                     盘点计划、任务、明细
│  ├─ Wms.Contracts/                    DTO 与请求/响应契约
│  ├─ Wms.Application/                  用例接口、校验器、应用层抽象
│  ├─ Wms.Infrastructure/               EF Core、查询、事务、Outbox、审计、库存写入口
│  └─ Wms.Api/                          端点、认证授权、中间件、后台投递器
├─ tests/
│  ├─ Wms.Domain.Tests/                 领域测试 128 个
│  └─ Wms.Api.Tests/                    API 集成测试 57 个
├─ web/                                 Vue 3 前端与 Playwright E2E
├─ tools/                               verify / create-test-db / smoke-web / E2E 脚本
├─ Directory.Build.props
├─ .editorconfig
├─ AGENTS.md                            给 AI 的交接契约
└─ global.json                          锁定 SDK 10.0.404
```

---

## 七、常见问题

**Q：`dotnet` 命令报错找不到 SDK 10？**
用了 C 盘那个。改成完整路径 `D:\01-DevEnv\dotnet10\dotnet.exe`。

**Q：`dotnet build` 报错找不到项目？**
解决方案文件是 `Wms.slnx`（.NET 10 新格式），不是 `Wms.sln`。

**Q：`sqlcmd` 报 `Failed to load resource file SQLCMD.rll`？**
本机 `sqlcmd` 安装不完整。用 PowerShell 的 `Invoke-Sqlcmd`，或按
`docs/04-数据库设计.md` §8 用 `System.Data.SqlClient` 逐批执行。

**Q：E2E 启动失败？**
先确认 5173 / 5199 没被旧进程占用，再直接执行 `npx playwright test`。
不要依赖 `restart-and-e2e.cmd` 的隐藏子进程。

**Q：测试会不会写脏开发库？**
不会。API 测试固定连接 `WmsDb_Test`，测试工厂会核对数据库名，连错直接失败。
