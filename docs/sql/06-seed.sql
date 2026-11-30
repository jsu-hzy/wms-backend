/* ============================================================================
   06-seed.sql  ·  基础数据（开发环境）
   ----------------------------------------------------------------------------
   执行顺序：01 → 02 → 03 → 04 → 05 → 06(本文件)
   幂等：每段都先判断是否存在，可重复执行

   ⚠️ 密码哈希为开发占位值。S3 实现认证时会用 PBKDF2 重新生成，
      这里只是为了让"有用户可登录"这件事在数据层面成立。
   ============================================================================ */

:setvar DbName "WmsDb"
USE [$(DbName)];
GO


/* ── 1. 计量单位 ─────────────────────────────────────────────────────────── */
IF NOT EXISTS (SELECT 1 FROM dbo.Unit WHERE UnitCode = N'PCS')
    INSERT dbo.Unit (UnitCode, UnitName, DecimalPlaces) VALUES (N'PCS', N'件', 0);
IF NOT EXISTS (SELECT 1 FROM dbo.Unit WHERE UnitCode = N'KG')
    INSERT dbo.Unit (UnitCode, UnitName, DecimalPlaces) VALUES (N'KG', N'千克', 4);
IF NOT EXISTS (SELECT 1 FROM dbo.Unit WHERE UnitCode = N'M')
    INSERT dbo.Unit (UnitCode, UnitName, DecimalPlaces) VALUES (N'M', N'米', 3);
IF NOT EXISTS (SELECT 1 FROM dbo.Unit WHERE UnitCode = N'PLT')
    INSERT dbo.Unit (UnitCode, UnitName, DecimalPlaces) VALUES (N'PLT', N'托', 0);
GO


/* ── 2. 仓库（含在途虚拟仓） ─────────────────────────────────────────────── */
IF NOT EXISTS (SELECT 1 FROM dbo.Warehouse WHERE WarehouseCode = N'WH-01')
    INSERT dbo.Warehouse (WarehouseCode, WarehouseName, IsVirtual)
    VALUES (N'WH-01', N'长沙主仓', 0);

-- 在途虚拟仓：不是真实位置，货已发出未接收时挂在这里
IF NOT EXISTS (SELECT 1 FROM dbo.Warehouse WHERE WarehouseCode = N'WH-TRANSIT')
    INSERT dbo.Warehouse (WarehouseCode, WarehouseName, IsVirtual)
    VALUES (N'WH-TRANSIT', N'在途虚拟仓', 1);
GO


/* ── 3. 库区 ─────────────────────────────────────────────────────────────── */
DECLARE @wh bigint = (SELECT Id FROM dbo.Warehouse WHERE WarehouseCode = N'WH-01');

IF NOT EXISTS (SELECT 1 FROM dbo.Zone WHERE ZoneCode = N'Z-RCV')
    INSERT dbo.Zone (ZoneCode, ZoneName, WarehouseId, ZoneType) VALUES (N'Z-RCV', N'收货暂存区', @wh, 1);
IF NOT EXISTS (SELECT 1 FROM dbo.Zone WHERE ZoneCode = N'Z-A')
    INSERT dbo.Zone (ZoneCode, ZoneName, WarehouseId, ZoneType) VALUES (N'Z-A', N'A区存储', @wh, 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Zone WHERE ZoneCode = N'Z-B')
    INSERT dbo.Zone (ZoneCode, ZoneName, WarehouseId, ZoneType) VALUES (N'Z-B', N'B区存储', @wh, 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Zone WHERE ZoneCode = N'Z-SHIP')
    INSERT dbo.Zone (ZoneCode, ZoneName, WarehouseId, ZoneType) VALUES (N'Z-SHIP', N'发货区', @wh, 4);
IF NOT EXISTS (SELECT 1 FROM dbo.Zone WHERE ZoneCode = N'Z-QC')
    INSERT dbo.Zone (ZoneCode, ZoneName, WarehouseId, ZoneType) VALUES (N'Z-QC', N'待检区', @wh, 5);
GO


/* ── 4. 货位（每区给几个示例） ───────────────────────────────────────────── */
DECLARE @zrcv bigint = (SELECT Id FROM dbo.Zone WHERE ZoneCode = N'Z-RCV');
DECLARE @za bigint = (SELECT Id FROM dbo.Zone WHERE ZoneCode = N'Z-A');
DECLARE @zb bigint = (SELECT Id FROM dbo.Zone WHERE ZoneCode = N'Z-B');
DECLARE @zqc bigint = (SELECT Id FROM dbo.Zone WHERE ZoneCode = N'Z-QC');

IF NOT EXISTS (SELECT 1 FROM dbo.Location WHERE LocationCode = N'RCV-01')
    INSERT dbo.Location (LocationCode, ZoneId, MaxCapacity, PickSequence) VALUES (N'RCV-01', @zrcv, 99999, 0);
IF NOT EXISTS (SELECT 1 FROM dbo.Location WHERE LocationCode = N'QC-01')
    INSERT dbo.Location (LocationCode, ZoneId, MaxCapacity, PickSequence) VALUES (N'QC-01', @zqc, 99999, 0);

IF NOT EXISTS (SELECT 1 FROM dbo.Location WHERE LocationCode = N'A-01-01-01')
    INSERT dbo.Location (LocationCode, ZoneId, AisleCode, RackNo, LevelNo, PositionNo, MaxCapacity, PickSequence)
    VALUES (N'A-01-01-01', @za, N'01', N'01', 1, N'01', 1000, 10);
IF NOT EXISTS (SELECT 1 FROM dbo.Location WHERE LocationCode = N'A-01-01-02')
    INSERT dbo.Location (LocationCode, ZoneId, AisleCode, RackNo, LevelNo, PositionNo, MaxCapacity, PickSequence)
    VALUES (N'A-01-01-02', @za, N'01', N'01', 1, N'02', 1000, 20);
IF NOT EXISTS (SELECT 1 FROM dbo.Location WHERE LocationCode = N'A-01-02-01')
    INSERT dbo.Location (LocationCode, ZoneId, AisleCode, RackNo, LevelNo, PositionNo, MaxCapacity, PickSequence)
    VALUES (N'A-01-02-01', @za, N'01', N'02', 1, N'01', 1000, 30);
IF NOT EXISTS (SELECT 1 FROM dbo.Location WHERE LocationCode = N'B-01-01-01')
    INSERT dbo.Location (LocationCode, ZoneId, AisleCode, RackNo, LevelNo, PositionNo, MaxCapacity, PickSequence)
    VALUES (N'B-01-01-01', @zb, N'01', N'01', 1, N'01', 1000, 40);
GO


/* ── 5. 往来单位（供应商） ───────────────────────────────────────────────── */
IF NOT EXISTS (SELECT 1 FROM dbo.Partner WHERE PartnerCode = N'SUP-001')
    INSERT dbo.Partner (PartnerCode, PartnerName, PartnerType, ContactPerson, ContactPhone)
    VALUES (N'SUP-001', N'示例钢材供应商', 1, N'张三', N'13800000000');
GO


/* ── 6. 物料 ─────────────────────────────────────────────────────────────── */
IF NOT EXISTS (SELECT 1 FROM dbo.Material WHERE MaterialCode = N'MAT-001')
    INSERT dbo.Material (MaterialCode, MaterialName, Specification, CategoryCode, BaseUnitCode,
                         IsBatchManaged, IsShelfLifeManaged, IsInspectionExempt, SafetyStock)
    VALUES (N'MAT-001', N'冷轧钢板', N'1.5mm*1250mm', N'RAW', N'KG', 1, 0, 1, 500);

IF NOT EXISTS (SELECT 1 FROM dbo.Material WHERE MaterialCode = N'MAT-002')
    INSERT dbo.Material (MaterialCode, MaterialName, Specification, CategoryCode, BaseUnitCode,
                         IsBatchManaged, IsShelfLifeManaged, IsInspectionExempt, SafetyStock)
    VALUES (N'MAT-002', N'环氧树脂', N'工业级 20kg/桶', N'CHM', N'KG', 1, 1, 0, 100);

IF NOT EXISTS (SELECT 1 FROM dbo.Material WHERE MaterialCode = N'MAT-003')
    INSERT dbo.Material (MaterialCode, MaterialName, Specification, CategoryCode, BaseUnitCode,
                         IsBatchManaged, IsShelfLifeManaged, IsInspectionExempt, SafetyStock)
    VALUES (N'MAT-003', N'M8 螺栓', N'不锈钢 304', N'STD', N'PCS', 0, 0, 1, 2000);
GO


/* ── 7. 员工与库区绑定 ───────────────────────────────────────────────────── */
IF NOT EXISTS (SELECT 1 FROM dbo.Employee WHERE EmployeeNo = N'E001')
    INSERT dbo.Employee (EmployeeNo, EmployeeName) VALUES (N'E001', N'库管员甲');
IF NOT EXISTS (SELECT 1 FROM dbo.Employee WHERE EmployeeNo = N'E002')
    INSERT dbo.Employee (EmployeeNo, EmployeeName) VALUES (N'E002', N'库管员乙');

DECLARE @emp1 bigint = (SELECT Id FROM dbo.Employee WHERE EmployeeNo = N'E001');
DECLARE @emp2 bigint = (SELECT Id FROM dbo.Employee WHERE EmployeeNo = N'E002');
DECLARE @zab bigint = (SELECT Id FROM dbo.Zone WHERE ZoneCode = N'Z-A');
DECLARE @zbb bigint = (SELECT Id FROM dbo.Zone WHERE ZoneCode = N'Z-B');

IF NOT EXISTS (SELECT 1 FROM dbo.EmployeeZone WHERE EmployeeId = @emp1 AND ZoneId = @zab)
    INSERT dbo.EmployeeZone (EmployeeId, ZoneId) VALUES (@emp1, @zab);
IF NOT EXISTS (SELECT 1 FROM dbo.EmployeeZone WHERE EmployeeId = @emp2 AND ZoneId = @zbb)
    INSERT dbo.EmployeeZone (EmployeeId, ZoneId) VALUES (@emp2, @zbb);
GO


/* ── 8. 角色 / 权限 / 用户 ───────────────────────────────────────────────── */
IF NOT EXISTS (SELECT 1 FROM dbo.AppRole WHERE RoleCode = N'ADMIN')
    INSERT dbo.AppRole (RoleCode, RoleName) VALUES (N'ADMIN', N'系统管理员');
IF NOT EXISTS (SELECT 1 FROM dbo.AppRole WHERE RoleCode = N'PICKER')
    INSERT dbo.AppRole (RoleCode, RoleName) VALUES (N'PICKER', N'拣货员');

-- 权限点按「模块.动作」命名：代码里靠字符串判断，改角色不用改代码
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'inbound.view')
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType) VALUES (N'inbound.view', N'入库查询', 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'inbound.receive')
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType) VALUES (N'inbound.receive', N'收货', 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'outbound.pick.claim')
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType) VALUES (N'outbound.pick.claim', N'领取任务单', 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'outbound.pick.submit')
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType) VALUES (N'outbound.pick.submit', N'提交拣货', 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'inventory.view')
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType) VALUES (N'inventory.view', N'库存查询', 2);
IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'report.view')
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType) VALUES (N'report.view', N'报表查看', 2);
GO

DECLARE @roleAdmin bigint = (SELECT Id FROM dbo.AppRole WHERE RoleCode = N'ADMIN');
INSERT dbo.RolePermission (RoleId, PermissionId)
SELECT @roleAdmin, p.Id FROM dbo.Permission p
WHERE NOT EXISTS (SELECT 1 FROM dbo.RolePermission rp WHERE rp.RoleId = @roleAdmin AND rp.PermissionId = p.Id);
GO

-- 开发用账号：admin（初始哈希为占位；密码由 tools/seed-demo-data.ps1 重置为 Admin@12345）
IF NOT EXISTS (SELECT 1 FROM dbo.AppUser WHERE UserName = N'admin')
    INSERT dbo.AppUser (UserName, PasswordHash, DisplayName)
    VALUES (N'admin', N'PLACEHOLDER_RESET_IN_S3', N'系统管理员');

DECLARE @userId bigint = (SELECT Id FROM dbo.AppUser WHERE UserName = N'admin');
DECLARE @roleId bigint = (SELECT Id FROM dbo.AppRole WHERE RoleCode = N'ADMIN');
IF NOT EXISTS (SELECT 1 FROM dbo.UserRole WHERE UserId = @userId AND RoleId = @roleId)
    INSERT dbo.UserRole (UserId, RoleId) VALUES (@userId, @roleId);
GO


/* ── 9. 单号规则 ─────────────────────────────────────────────────────────── */
WITH Rules AS (
    SELECT * FROM (VALUES
        (N'RECEIPT', N'收货单',     N'RC',   6),
        (N'PUTAWAY', N'上架任务',   N'PT',   6),
        (N'IQC',     N'质检单',     N'QC',   6),
        (N'REJECT',  N'拒收单',     N'RJ',   4),
        (N'REQ',     N'要料单',     N'RQ',   6),
        (N'PICK',    N'拣货任务单', N'PK',   6),
        (N'SHIP',    N'发货单',     N'SH',   6),
        (N'RCVREC',  N'接收记录',   N'RV',   6),
        (N'STOCK',   N'盘点计划',   N'ST',   4),
        (N'TRANSFER',N'移库单',     N'TR',   6)
    ) AS t (RuleCode, RuleName, Prefix, SeqLength)
)
INSERT dbo.NumberingRule (RuleCode, RuleName, Prefix, DatePattern, SeqLength, CurrentValue, ResetCycle, LastResetDate)
SELECT r.RuleCode, r.RuleName, r.Prefix, N'yyyyMMdd', r.SeqLength, 0, 1, CAST(SYSDATETIME() AS date)
FROM Rules r
WHERE NOT EXISTS (SELECT 1 FROM dbo.NumberingRule n WHERE n.RuleCode = r.RuleCode);
GO


/* ── 10. 下架策略（默认 FIFO + 库位 + 强管控） ───────────────────────────── */
DECLARE @whId bigint = (SELECT Id FROM dbo.Warehouse WHERE WarehouseCode = N'WH-01');
IF NOT EXISTS (SELECT 1 FROM dbo.OutboundStrategy WHERE WarehouseId = @whId)
    INSERT dbo.OutboundStrategy (WarehouseId, StrategyType, ControlDimension, StrongControl)
    VALUES (@whId, 1, 1, 1);   -- FIFO + 按库位推荐 + 强管控
GO


PRINT N'06-seed.sql 执行完成：基础数据已就绪（账号 admin，密码需由 seed-demo-data.ps1 重置为 Admin@12345）';
GO
