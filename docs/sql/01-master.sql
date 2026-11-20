:setvar DbName "WmsDb"
/* ============================================================================
   01-master.sql  ·  WMS 主数据域（M0）
   ----------------------------------------------------------------------------
   执行顺序：01 → 02 → 03 → 04 → 05 → 06(seed) → 07(report views)

   库名占位：$(DbName)
     · 默认值由首行 :setvar 提供，所以原来的命令一个字都不用改：
         sqlcmd -S . -E -f 65001 -i 01-master.sql -b
     · 要建到别的库（如 WmsDb_Test），用 tools/create-test-db.ps1。
       它执行时会忽略 :setvar 行、自己替换占位符 —— 因为 sqlcmd 的 :setvar
       会覆盖命令行 -v 传入的值，靠 -v 切库在这里是行不通的。

  ⚠️ 本脚本会【删除并重建】$(DbName)，仅用于开发/测试环境。
     生产环境必须改用增量迁移脚本，由 DBA 审核后执行。
   ============================================================================ */

USE master;
GO

IF DB_ID(N'$(DbName)') IS NOT NULL
BEGIN
    ALTER DATABASE [$(DbName)] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [$(DbName)];
END
GO

CREATE DATABASE [$(DbName)];
GO

ALTER DATABASE [$(DbName)] SET RECOVERY SIMPLE;   -- 开发环境用简单恢复模式，避免日志暴涨
GO

USE [$(DbName)];
GO


/* ============================================================================
   1. 计量单位
   ============================================================================ */
CREATE TABLE dbo.Unit
(
    UnitCode            nvarchar(16)  NOT NULL,   -- 单位编码，如 KG / PCS / M
    UnitName            nvarchar(32)  NOT NULL,   -- 单位名称，如 千克
    DecimalPlaces       tinyint       NOT NULL CONSTRAINT DF_Unit_DecimalPlaces DEFAULT(4),
                                                  -- 该单位允许的小数位（件数=0，重量=4）
    IsActive            bit           NOT NULL CONSTRAINT DF_Unit_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Unit_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Unit_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Unit PRIMARY KEY CLUSTERED (UnitCode)
);
GO


/* ============================================================================
   2. 物料主数据
   ----------------------------------------------------------------------------
   三个开关（IsBatchManaged / IsShelfLifeManaged / IsInspectionExempt）决定了下游行为：
     - 不管批次 → 收货时批次号为空，FEFO 策略对该物料无效
     - 不管效期 → 不做效期预警，拣货不校验过期
     - 免检     → 收货后直接进"可用"，不进"待检"
   ============================================================================ */
CREATE TABLE dbo.Material
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    MaterialCode        nvarchar(32)  NOT NULL,   -- 物料编码（业务唯一）
    MaterialName        nvarchar(100) NOT NULL,   -- 物料名称
    Specification       nvarchar(200) NULL,       -- 规格型号
    CategoryCode        nvarchar(32)  NULL,       -- 物料分类编码
    BaseUnitCode        nvarchar(16)  NOT NULL,   -- 基本计量单位
    IsBatchManaged      bit           NOT NULL CONSTRAINT DF_Material_IsBatchManaged DEFAULT(0),
    IsShelfLifeManaged  bit           NOT NULL CONSTRAINT DF_Material_IsShelfLifeManaged DEFAULT(0),
    IsInspectionExempt  bit           NOT NULL CONSTRAINT DF_Material_IsInspectionExempt DEFAULT(0),
    SafetyStock         decimal(18,4) NOT NULL CONSTRAINT DF_Material_SafetyStock DEFAULT(0),
                                                  -- 安全库存，用于预警报表
    IsActive            bit           NOT NULL CONSTRAINT DF_Material_IsActive DEFAULT(1),
    Remark              nvarchar(500) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Material_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Material_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Material PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Material_Code UNIQUE (MaterialCode),
    CONSTRAINT FK_Material_Unit FOREIGN KEY (BaseUnitCode) REFERENCES dbo.Unit (UnitCode),
    CONSTRAINT CK_Material_SafetyStock CHECK (SafetyStock >= 0)
);
GO

CREATE INDEX IX_Material_Name ON dbo.Material (MaterialName) INCLUDE (MaterialCode, BaseUnitCode);
GO


/* ============================================================================
   3. 单位换算（主单位 ↔ 辅单位）
   ----------------------------------------------------------------------------
   Factor 的含义：1 个 FromUnit = Factor 个 ToUnit
   例：1 托 = 50 包 → FromUnitCode=PLT, ToUnitCode=PKG, Factor=50
   注意：进销存里换算率用 decimal(18,6)，不用 float —— 浮点会让换算结果出现尾差
   ============================================================================ */
CREATE TABLE dbo.UnitConversion
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    MaterialId          bigint        NOT NULL,
    FromUnitCode        nvarchar(16)  NOT NULL,
    ToUnitCode          nvarchar(16)  NOT NULL,
    Factor              decimal(18,6) NOT NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_UnitConversion_CreatedAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_UnitConversion PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_UnitConversion UNIQUE (MaterialId, FromUnitCode, ToUnitCode),
    CONSTRAINT FK_UnitConversion_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT CK_UnitConversion_Factor CHECK (Factor > 0)
);
GO


/* ============================================================================
   4. 仓库
   ----------------------------------------------------------------------------
   IsVirtual = 1 表示"在途虚拟仓"：货已发出、还没被接收方确认时，库存挂在这里。
   它不是物理位置，不参与货位管理，报表统计时必须能排除。
   ============================================================================ */
CREATE TABLE dbo.Warehouse
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    WarehouseCode       nvarchar(16)  NOT NULL,
    WarehouseName       nvarchar(64)  NOT NULL,
    IsVirtual           bit           NOT NULL CONSTRAINT DF_Warehouse_IsVirtual DEFAULT(0),
    IsActive            bit           NOT NULL CONSTRAINT DF_Warehouse_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Warehouse_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Warehouse_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Warehouse PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Warehouse_Code UNIQUE (WarehouseCode)
);
GO


/* ============================================================================
   5. 库区
   ----------------------------------------------------------------------------
   ZoneType：1=收货区 2=存储区 3=拣货区 4=发货区 5=不良品区 6=在途虚拟
   任务单按"物料所在库区"分配给对应人员，所以库区是权限与作业分派的最小单位。
   ============================================================================ */
CREATE TABLE dbo.Zone
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ZoneCode            nvarchar(16)  NOT NULL,
    ZoneName            nvarchar(64)  NOT NULL,
    WarehouseId         bigint        NOT NULL,
    ZoneType            tinyint       NOT NULL CONSTRAINT DF_Zone_ZoneType DEFAULT(2),
    IsActive            bit           NOT NULL CONSTRAINT DF_Zone_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Zone_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Zone_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Zone PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Zone_Code UNIQUE (ZoneCode),
    CONSTRAINT FK_Zone_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT CK_Zone_ZoneType CHECK (ZoneType BETWEEN 1 AND 6)
);
GO


/* ============================================================================
   6. 货位
   ----------------------------------------------------------------------------
   PickSequence 用来排拣货路径：数值小的先拣，避免操作员在仓库里来回跑。
   MaxCapacity 用于上架时推荐货位（超容量的不推荐），单位与物料基本单位一致。
   ============================================================================ */
CREATE TABLE dbo.Location
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    LocationCode        nvarchar(32)  NOT NULL,   -- 货位编码，如 A-01-02-03（区-排-列-层）
    ZoneId              bigint        NOT NULL,
    AisleCode           nvarchar(8)   NULL,       -- 巷道
    RackNo              nvarchar(8)   NULL,       -- 货架
    LevelNo             tinyint       NULL,       -- 层
    PositionNo          nvarchar(8)   NULL,       -- 位
    MaxCapacity         decimal(18,4) NOT NULL CONSTRAINT DF_Location_MaxCapacity DEFAULT(0),
    IsMixAllowed        bit           NOT NULL CONSTRAINT DF_Location_IsMixAllowed DEFAULT(1),
                                                  -- 是否允许混放不同物料/批次
    PickSequence        int           NOT NULL CONSTRAINT DF_Location_PickSequence DEFAULT(0),
    IsActive            bit           NOT NULL CONSTRAINT DF_Location_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Location_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Location_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Location PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Location_Code UNIQUE (LocationCode),
    CONSTRAINT FK_Location_Zone FOREIGN KEY (ZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT CK_Location_MaxCapacity CHECK (MaxCapacity >= 0)
);
GO

CREATE INDEX IX_Location_Zone ON dbo.Location (ZoneId, PickSequence) INCLUDE (LocationCode, IsActive);
GO


/* ============================================================================
   7. 往来单位（供应商 + 客户合并）
   ----------------------------------------------------------------------------
   为什么合并：两者字段完全相同（编码/名称/联系人/电话/是否启用），
   分开建会产生两张几乎一样的表和两套 CRUD。
   PartnerType：1=供应商 2=客户 3=两者都是
   ============================================================================ */
CREATE TABLE dbo.Partner
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    PartnerCode         nvarchar(32)  NOT NULL,
    PartnerName         nvarchar(100) NOT NULL,
    PartnerType         tinyint       NOT NULL,   -- 1供应商 2客户 3两者
    ContactPerson       nvarchar(50)  NULL,
    ContactPhone        nvarchar(32)  NULL,
    Address             nvarchar(200) NULL,
    IsActive            bit           NOT NULL CONSTRAINT DF_Partner_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Partner_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Partner_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Partner PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Partner_Code UNIQUE (PartnerCode),
    CONSTRAINT CK_Partner_Type CHECK (PartnerType BETWEEN 1 AND 3)
);
GO


/* ============================================================================
   8. 员工与库区绑定
   ----------------------------------------------------------------------------
   EmployeeZone 是多对多：一人可管多个库区，一个库区有多人。
   这张表直接决定 PDA 的数据权限 ——"只能看到自己绑定库区的任务"。
   ============================================================================ */
CREATE TABLE dbo.Employee
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    EmployeeNo          nvarchar(32)  NOT NULL,
    EmployeeName        nvarchar(50)  NOT NULL,
    IsActive            bit           NOT NULL CONSTRAINT DF_Employee_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Employee_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Employee_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Employee PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Employee_No UNIQUE (EmployeeNo)
);
GO

CREATE TABLE dbo.EmployeeZone
(
    EmployeeId          bigint        NOT NULL,
    ZoneId              bigint        NOT NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_EmployeeZone_CreatedAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_EmployeeZone PRIMARY KEY CLUSTERED (EmployeeId, ZoneId),
    CONSTRAINT FK_EmployeeZone_Employee FOREIGN KEY (EmployeeId) REFERENCES dbo.Employee (Id),
    CONSTRAINT FK_EmployeeZone_Zone FOREIGN KEY (ZoneId) REFERENCES dbo.Zone (Id)
);
GO


/* ============================================================================
   9. 单号规则
   ----------------------------------------------------------------------------
   为什么不用 max(单号)+1：并发下必然重号。
   为什么不用 Redis INCR：Redis 挂了/事务回滚会跳号或重号。
   本方案：UPDATE ... OUTPUT 一条语句原子取号，SQL Server 保证行锁。
   ResetCycle：0=不重置 1=按日 2=按月
   ============================================================================ */
CREATE TABLE dbo.NumberingRule
(
    RuleCode            nvarchar(32)  NOT NULL,   -- 规则编码，如 PICK / RECEIPT / SHIP
    RuleName            nvarchar(64)  NOT NULL,
    Prefix              nvarchar(16)  NOT NULL,   -- 前缀，如 PK
    DatePattern         nvarchar(16)  NOT NULL CONSTRAINT DF_NumberingRule_DatePattern DEFAULT(N'yyyyMMdd'),
    SeqLength           tinyint       NOT NULL CONSTRAINT DF_NumberingRule_SeqLength DEFAULT(6),
    CurrentValue        bigint        NOT NULL CONSTRAINT DF_NumberingRule_CurrentValue DEFAULT(0),
    ResetCycle          tinyint       NOT NULL CONSTRAINT DF_NumberingRule_ResetCycle DEFAULT(1),
    LastResetDate       date          NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_NumberingRule_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_NumberingRule PRIMARY KEY CLUSTERED (RuleCode),
    CONSTRAINT CK_NumberingRule_ResetCycle CHECK (ResetCycle BETWEEN 0 AND 2)
);
GO


/* ============================================================================
   10. 身份与权限（RBAC 四要素：用户 - 角色 - 权限 - 资源）
   ----------------------------------------------------------------------------
   PermissionType：1=菜单 2=操作点 3=接口
   前端只做显隐体验，后端接口必须二次校验，否则改个前端就能越权。
   ============================================================================ */
CREATE TABLE dbo.AppUser
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    UserName            nvarchar(50)  NOT NULL,
    PasswordHash        nvarchar(256) NOT NULL,   -- PBKDF2/BCrypt 加盐哈希，绝不存明文
    DisplayName         nvarchar(50)  NOT NULL,
    EmployeeId          bigint        NULL,
    IsActive            bit           NOT NULL CONSTRAINT DF_AppUser_IsActive DEFAULT(1),
    IsLocked            bit           NOT NULL CONSTRAINT DF_AppUser_IsLocked DEFAULT(0),
    FailedLoginCount    int           NOT NULL CONSTRAINT DF_AppUser_FailedLoginCount DEFAULT(0),
    LastLoginAt         datetime2(3)  NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_AppUser_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_AppUser_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_AppUser PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_AppUser_UserName UNIQUE (UserName),
    CONSTRAINT FK_AppUser_Employee FOREIGN KEY (EmployeeId) REFERENCES dbo.Employee (Id)
);
GO

CREATE TABLE dbo.AppRole
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    RoleCode            nvarchar(32)  NOT NULL,
    RoleName            nvarchar(64)  NOT NULL,
    IsActive            bit           NOT NULL CONSTRAINT DF_AppRole_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_AppRole_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_AppRole PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_AppRole_Code UNIQUE (RoleCode)
);
GO

CREATE TABLE dbo.Permission
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    PermissionCode      nvarchar(64)  NOT NULL,   -- 如 outbound.pick.submit，代码里靠它判断
    PermissionName      nvarchar(64)  NOT NULL,
    PermissionType      tinyint       NOT NULL,   -- 1菜单 2操作点 3接口
    ParentId            bigint        NULL,       -- 菜单树
    SortOrder           int           NOT NULL CONSTRAINT DF_Permission_SortOrder DEFAULT(0),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Permission_CreatedAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_Permission PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Permission_Code UNIQUE (PermissionCode),
    CONSTRAINT FK_Permission_Parent FOREIGN KEY (ParentId) REFERENCES dbo.Permission (Id),
    CONSTRAINT CK_Permission_Type CHECK (PermissionType BETWEEN 1 AND 3)
);
GO

CREATE TABLE dbo.UserRole
(
    UserId              bigint        NOT NULL,
    RoleId              bigint        NOT NULL,
    CONSTRAINT PK_UserRole PRIMARY KEY CLUSTERED (UserId, RoleId),
    CONSTRAINT FK_UserRole_User FOREIGN KEY (UserId) REFERENCES dbo.AppUser (Id),
    CONSTRAINT FK_UserRole_Role FOREIGN KEY (RoleId) REFERENCES dbo.AppRole (Id)
);
GO

CREATE TABLE dbo.RolePermission
(
    RoleId              bigint        NOT NULL,
    PermissionId        bigint        NOT NULL,
    CONSTRAINT PK_RolePermission PRIMARY KEY CLUSTERED (RoleId, PermissionId),
    CONSTRAINT FK_RolePermission_Role FOREIGN KEY (RoleId) REFERENCES dbo.AppRole (Id),
    CONSTRAINT FK_RolePermission_Permission FOREIGN KEY (PermissionId) REFERENCES dbo.Permission (Id)
);
GO


/* ============================================================================
   表级说明（SSMS 里鼠标悬停能看到）
   ============================================================================ */
EXEC sp_addextendedproperty N'MS_Description', N'计量单位', N'SCHEMA', N'dbo', N'TABLE', N'Unit';
EXEC sp_addextendedproperty N'MS_Description', N'物料主数据', N'SCHEMA', N'dbo', N'TABLE', N'Material';
EXEC sp_addextendedproperty N'MS_Description', N'单位换算', N'SCHEMA', N'dbo', N'TABLE', N'UnitConversion';
EXEC sp_addextendedproperty N'MS_Description', N'仓库（IsVirtual=1 为在途虚拟仓）', N'SCHEMA', N'dbo', N'TABLE', N'Warehouse';
EXEC sp_addextendedproperty N'MS_Description', N'库区', N'SCHEMA', N'dbo', N'TABLE', N'Zone';
EXEC sp_addextendedproperty N'MS_Description', N'货位', N'SCHEMA', N'dbo', N'TABLE', N'Location';
EXEC sp_addextendedproperty N'MS_Description', N'往来单位（供应商/客户）', N'SCHEMA', N'dbo', N'TABLE', N'Partner';
EXEC sp_addextendedproperty N'MS_Description', N'员工', N'SCHEMA', N'dbo', N'TABLE', N'Employee';
EXEC sp_addextendedproperty N'MS_Description', N'员工-库区绑定（决定 PDA 数据权限）', N'SCHEMA', N'dbo', N'TABLE', N'EmployeeZone';
EXEC sp_addextendedproperty N'MS_Description', N'单号生成规则', N'SCHEMA', N'dbo', N'TABLE', N'NumberingRule';
EXEC sp_addextendedproperty N'MS_Description', N'登录用户', N'SCHEMA', N'dbo', N'TABLE', N'AppUser';
EXEC sp_addextendedproperty N'MS_Description', N'角色', N'SCHEMA', N'dbo', N'TABLE', N'AppRole';
EXEC sp_addextendedproperty N'MS_Description', N'权限点（菜单/操作点/接口）', N'SCHEMA', N'dbo', N'TABLE', N'Permission';
GO

PRINT N'01-master.sql 执行完成：主数据域 15 张表';
GO
