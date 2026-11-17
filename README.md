# WMS 仓库管理系统（后端）

制造业仓库管理系统，ASP.NET Core + EF Core + SQL Server，前后端分离。

**当前进度**：阶段三（骨架 + 领域层）。业务与技术方案见 `docs/`。

---

## 一、环境要求

| 项 | 本机情况 | 说明 |
|---|---|---|
| .NET SDK | `10.0.404`，装在 `D:\01-DevEnv\dotnet10` | **不在 C 盘**，需要单独调用或用 PATH |
| SQL Server | 2022 Developer，默认实例 | 已运行 |
| Redis | 已安装并运行 | 阶段五才会用到 |
| Node.js | v22 | 前端阶段用 |

> 因为 SDK 装在 D 盘而不是默认位置，直接敲 `dotnet` 会用到 C 盘那个旧版本（SDK 9）。
> 下面所有命令都用完整路径 `D:\01-DevEnv\dotnet10\dotnet.exe`。

### 如果想让 `dotnet` 命令直接指向 10.0（可选，一次配置长期有效）

```powershell
# 把 D 盘 dotnet 加到当前用户 PATH 的最前面
$env:Path = "D:\01-DevEnv\dotnet10;" + $env:Path
[Environment]::SetEnvironmentVariable("Path", "D:\01-DevEnv\dotnet10;" + [Environment]::GetEnvironmentVariable("Path","User"), "User")
```

改完**要重开终端**才生效。验证：`dotnet --version` 应输出 `10.0.404`。

> 注意：不要设 `DOTNET_ROOT`。设了会让 C 盘那些 net8/net9 的老项目找不到运行时。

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
| ⬜ 下一步（S2） | 数据库设计：ER 图 + 建表脚本 + 索引 + EF Core 迁移 |
| ⬜ S3 | 主数据 + 认证授权（JWT + RBAC） |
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
