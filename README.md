# WMS 仓库管理系统（后端）

制造业仓库管理系统，ASP.NET Core + EF Core + SQL Server，前后端分离。

**当前进度**：骨架与领域层已完成并验证；业务功能（入库/出库/盘点）尚未开始，等 S2 建表。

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
| 版本控制 | 已 `git init`，首次提交 `a62d4e8`，改坏了能回滚 |
| 环境 | .NET 10 已加入用户 PATH，`dotnet --version` 应为 `10.0.404` |
| 契约 | `AGENTS.md`（给 AI）+ `docs/03`（给人） |

---

## 一、环境要求

| 项 | 本机情况 | 说明 |
|---|---|---|
| .NET SDK | `10.0.404`，装在 `D:\01-DevEnv\dotnet10` | **不在 C 盘**，需要单独调用或用 PATH |
| SQL Server | 2022 Developer，默认实例 | 已运行 |
| Redis | 已安装并运行 | 阶段五才会用到 |
| Node.js | v22 | 前端阶段用 |

> SDK 装在 D 盘而不是默认位置。**已把它加到用户 PATH 最前面**，所以新开的终端里
> 直接敲 `dotnet` 就是 10.0.404。
> 如果 `dotnet --version` 仍显示 9.x，说明终端是旧会话（PATH 改动只对新进程生效），
> 重开终端即可；或用完整路径 `D:\01-DevEnv\dotnet10\dotnet.exe`。

### PATH 是怎么配的（如需回滚或换机器）

```powershell
# 查看当前用户 PATH 开头
[Environment]::GetEnvironmentVariable("Path","User")

# 回滚：从用户 PATH 里去掉 D:\01-DevEnv\dotnet10
$p = [Environment]::GetEnvironmentVariable("Path","User")
[Environment]::SetEnvironmentVariable("Path", ($p -replace [regex]::Escape("D:\01-DevEnv\dotnet10;"), ""), "User")
```

> 注意：**不要设 `DOTNET_ROOT`**。设了会让 C 盘那些 net8/net9 的老项目找不到运行时。

---

## 二、跑起来（三步）

```powershell
# 1. 进项目目录
cd E:\04-Projects\WmsBackend

# 2. 编译（第一次会还原 NuGet 包）
D:\01-DevEnv\dotnet10\dotnet.exe build Wms.slnx

# 3. 启动
D:\01-DevEnv\dotnet10\dotnet.exe run --project src\Wms.Api --urls http://localhost:5180
```

看到 `Now listening on: http://localhost:5180` 就是成功了。

### 验证它真的在跑

浏览器打开 `http://localhost:5180/health`，应返回：

```json
{ "status": "ok", "service": "Wms.Api", "time": "..." }
```

### 看状态机的实际效果（这是本阶段最值得玩的部分）

用 PowerShell 调（`curl` 在 Windows 上语法容易出错，用这个）：

```powershell
$body = '{"requiredQty":10,"actions":["claim","start","scan:6","scan:6","submit"]}'
Invoke-RestMethod -Uri http://localhost:5180/api/v1/demo/pick-task/flow `
  -Method Post -ContentType 'application/json' -Body $body | ConvertTo-Json -Depth 5
```

你会看到**第 4 步 `scan:6` 被拒绝**，因为需求 10、已拣 6，再扫 6 就超了。
拒绝对应的 `message` 里有明确原因，状态和已拣数量都没被改动。

再试一组非法操作：

```powershell
$body = '{"requiredQty":10,"actions":["start","claim","claim","submit"]}'
Invoke-RestMethod -Uri http://localhost:5180/api/v1/demo/pick-task/flow `
  -Method Post -ContentType 'application/json' -Body $body | ConvertTo-Json -Depth 5
```

四步全失败，每一步都告诉你「当前状态是什么、要求状态是什么」。

---

## 三、跑测试

```powershell
D:\01-DevEnv\dotnet10\dotnet.exe test tests/Wms.Domain.Tests
```

应该看到 `通过: 19`。

这 19 个测试不用数据库、不用起服务，跑完不到 1 秒 ——
因为领域层是纯 C#，没有任何外部依赖。这是分层带来的直接好处。

---

## 三半、数据库（已建好，41 张表）

数据库 `WmsDb` 已在本机 SQL Server 建好并通过验证。**正常情况下你不用重建**。

需要重建时（比如改坏了），按顺序执行 `docs/sql/` 下的 6 个脚本：

```powershell
# 01 会删库重建，仅限开发环境！生产环境必须走增量迁移脚本
$dir = 'E:\04-Projects\WmsBackend\docs\sql'
foreach ($f in @('01-master.sql','02-inventory.sql','03-inbound.sql','04-outbound.sql','05-stocktaking.sql','06-seed.sql')) {
    Write-Host "执行 $f ..."
    sqlcmd -S . -E -f 65001 -b -i (Join-Path $dir $f)
}
```

> 本机 `sqlcmd` 缺 `sqlcmd.rll`，上面命令可能报「Failed to load resource file」。
> 那就改用 PowerShell + `System.Data.SqlClient` 按 `GO` 分割逐批执行，
> 具体写法见 `docs/04-数据库设计.md` §8。

验证是否成功：

```sql
USE WmsDb;
SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo');   -- 应为 41
```

设计说明（表清单、ER 图、索引、容量规划）见 `docs/04-数据库设计.md`。

---

## 四、目录结构

```
WmsBackend/
├─ docs/                                 设计与说明文档
│  ├─ 01-业务梳理与模块划分.md
│  ├─ 02-技术栈选型.md
│  └─ 03-代码结构与阅读指南.md          ← 先看这个再看代码
├─ src/
│  ├─ Wms.Domain/                        领域层（纯 C#，不依赖任何框架）
│  │  ├─ Common/                         Entity、AggregateRoot、Quantity、DomainException
│  │  ├─ Inventory/                      InventoryBalance、InventoryStatus、StockMoveType
│  │  └─ Outbound/                       PickTask、PickTaskStatus、领域事件
│  ├─ Wms.Contracts/                     DTO 与接口契约（对外可见的数据形状）
│  ├─ Wms.Application/                   用例编排（本阶段为空，S4 开始填充）
│  ├─ Wms.Infrastructure/                EF Core、Redis（本阶段为空）
│  └─ Wms.Api/                           Controller / 端点 / 中间件
├─ tests/
│  ├─ Wms.Domain.Tests/                  领域逻辑测试（19 个，已全绿）
│  └─ Wms.Api.Tests/                     集成测试（待填充）
├─ Directory.Build.props                 统一编译配置
├─ .editorconfig                         命名与代码风格规范（工具化约束）
└─ global.json                           锁定 SDK 10.0.404
```

**为什么没有 `Class1.cs` 之类的空文件**：空壳类会让人误以为那里有实现。

---

## 五、已完成 / 待完成

| 状态 | 内容 |
|---|---|
| ✅ 已完成 | 解决方案与分层骨架、统一编译配置、领域层三个核心类（数量值对象/库存余额/拣货任务状态机）、19 个单元测试、全局异常处理、健康检查、状态机演示端点 |
| ✅ 数据库结构 | **41 张表已建并实测通过**（`docs/sql/`），设计说明见 `docs/04-数据库设计.md` |
| ⬜ 下一步（S2 剩余） | EF Core 实体映射 + 迁移 + 库存对账 Job |
| ⬜ S3 | 主数据 CRUD + 认证授权（JWT + RBAC） |
| ⬜ S4 | 入库域（收货 → 质检 → 上架） |
| ⬜ S5 | 库存域 + 出库域（并发扣减是重点） |
| ⬜ S6 | 盘点域 + 报表域 |
| ⬜ S7 | 前端（Vue3 + Element Plus）与生产化 |

---

## 六、常见问题

**Q：`dotnet` 命令报错找不到 SDK 10？**
用了 C 盘那个。改成完整路径 `D:\01-DevEnv\dotnet10\dotnet.exe`。

**Q：`dotnet build` 报错找不到项目？**
解决方案文件是 `Wms.slnx`（.NET 10 新格式），不是 `Wms.sln`。命令里写对扩展名。

**Q：Visual Studio 打不开 `.slnx`？**
需要 VS 2022 17.14 或更高。旧版本用 `dotnet build` + VS Code 即可。

**Q：端口 5180 被占用？**
换一个：`--urls http://localhost:5181`。
