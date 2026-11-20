/* ============================================================================
   05-stocktaking.sql  ·  盘点域 + 作业域（M1）
   ----------------------------------------------------------------------------
   这两块属于 M1（M0 跑通后再做），但表结构现在就定，
   因为「以后再加表」比「当初设计对」贵得多 —— 尤其是盘点，
   它要和库存余额、批次、货位全部对齐，晚加会牵动已有数据。

   盘点两条正交的轴：
     StocktakeMode  静态(冻结库区，期间不许作业) / 动态(不冻结，边作业边盘)
     BlindCount     明盘(能看账面数量) / 暗盘(看不到，防止照着账面填)
   ============================================================================ */

:setvar DbName "WmsDb"
USE [$(DbName)];
GO


/* ============================================================================
   1. 盘点计划
   ----------------------------------------------------------------------------
   Status：1新建 2进行中 3已完成 4已取消
   静态盘点会冻结库区：冻结期间该库区的出入库作业被拒绝，
   所以必须记录冻结范围（WarehouseId / ZoneId），解冻时按它恢复。
   ============================================================================ */
CREATE TABLE dbo.StocktakePlan
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    PlanNo              nvarchar(32)  NOT NULL,
    PlanName            nvarchar(100) NOT NULL,
    WarehouseId         bigint        NOT NULL,
    ZoneId              bigint        NULL,       -- 为空表示全仓盘点
    StocktakeMode       tinyint       NOT NULL CONSTRAINT DF_StocktakePlan_Mode DEFAULT(1),
                                                  -- 1静态（冻结库区） 2动态（不冻结）
    BlindCount          bit           NOT NULL CONSTRAINT DF_StocktakePlan_Blind DEFAULT(0),
                                                  -- 0明盘 1暗盘
    Status              tinyint       NOT NULL CONSTRAINT DF_StocktakePlan_Status DEFAULT(1),
    PlannedDate         date          NOT NULL,
    StartedAt           datetime2(3)  NULL,
    CompletedAt         datetime2(3)  NULL,
    Remark              nvarchar(500) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_StocktakePlan_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_StocktakePlan_CreatedBy DEFAULT(N'system'),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_StocktakePlan PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_StocktakePlan_No UNIQUE (PlanNo),
    CONSTRAINT FK_StocktakePlan_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT FK_StocktakePlan_Zone FOREIGN KEY (ZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT CK_StocktakePlan_Mode CHECK (StocktakeMode BETWEEN 1 AND 2),
    CONSTRAINT CK_StocktakePlan_Status CHECK (Status BETWEEN 1 AND 4)
);
GO


/* ============================================================================
   2. 盘点任务（按库区/货位分派到人）
   ============================================================================ */
CREATE TABLE dbo.StocktakeTask
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    StocktakePlanId     bigint        NOT NULL,
    TaskNo              nvarchar(32)  NOT NULL,
    ZoneId              bigint        NOT NULL,
    LocationId          bigint        NULL,       -- 按货位分派时填
    AssigneeId          bigint        NULL,       -- 盘点人
    Status              tinyint       NOT NULL CONSTRAINT DF_StocktakeTask_Status DEFAULT(1),
                                                  -- 1待盘点 2盘点中 3已完成
    StartedAt           datetime2(3)  NULL,
    CompletedAt         datetime2(3)  NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_StocktakeTask_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_StocktakeTask PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_StocktakeTask_No UNIQUE (TaskNo),
    CONSTRAINT FK_StocktakeTask_Plan FOREIGN KEY (StocktakePlanId) REFERENCES dbo.StocktakePlan (Id),
    CONSTRAINT FK_StocktakeTask_Zone FOREIGN KEY (ZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT FK_StocktakeTask_Location FOREIGN KEY (LocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT FK_StocktakeTask_Assignee FOREIGN KEY (AssigneeId) REFERENCES dbo.Employee (Id),
    CONSTRAINT CK_StocktakeTask_Status CHECK (Status BETWEEN 1 AND 3)
);
GO

CREATE INDEX IX_StocktakeTask_Plan ON dbo.StocktakeTask (StocktakePlanId, Status) INCLUDE (TaskNo, ZoneId, AssigneeId);
GO


/* ============================================================================
   3. 盘点明细
   ----------------------------------------------------------------------------
   设计要点一：VarianceQuantity 用【计算列】
     差异 = 实盘 - 账面，永远由数据库算。
     如果存成普通字段，就要在每个录入入口维护它，漏一次就永久错。

   设计要点二：SnapshotAt（盘点时点）
     动态盘点期间还在出入库，如果拿"当前库存"和实盘比，差异永远对不上。
     正确做法：行生成时记录那一刻的账面数量和时点，之后只和这个时点比。
     —— 这是盘点最容易做错的地方，也是很多人做出来的盘点"永远有差异"的原因。
   ============================================================================ */
CREATE TABLE dbo.StocktakeLine
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    StocktakeTaskId     bigint        NOT NULL,
    BalanceId           bigint        NULL,       -- 对应库存余额行（盘盈时可能为空）
    LabelId             bigint        NULL,
    MaterialId          bigint        NOT NULL,
    LocationId          bigint        NOT NULL,
    BatchNo             nvarchar(50)  NULL,
    UnitCode            nvarchar(16)  NOT NULL,
    BookQuantity        decimal(18,4) NOT NULL CONSTRAINT DF_StocktakeLine_Book DEFAULT(0),
                                                  -- 账面数量（生成时快照，之后不改）
    CountedQuantity     decimal(18,4) NULL,       -- 实盘数量（未盘时为 NULL，不能用 0 代替）
    VarianceQuantity    AS (CountedQuantity - BookQuantity) PERSISTED,
                                                  -- 差异：正=盘盈 负=盘亏，由数据库算
    SnapshotAt          datetime2(3)  NOT NULL CONSTRAINT DF_StocktakeLine_SnapshotAt DEFAULT(SYSDATETIME()),
    CountedAt           datetime2(3)  NULL,
    CountedBy           bigint        NULL,
    RecheckQuantity     decimal(18,4) NULL,       -- 复盘数量（第二人复核）
    RecheckedBy         bigint        NULL,
    RecheckedAt         datetime2(3)  NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_StocktakeLine_Status DEFAULT(1),
                                                  -- 1待盘 2已盘 3待复盘 4已确认 5已过账
    Remark              nvarchar(200) NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_StocktakeLine PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_StocktakeLine_Task FOREIGN KEY (StocktakeTaskId) REFERENCES dbo.StocktakeTask (Id),
    CONSTRAINT FK_StocktakeLine_Balance FOREIGN KEY (BalanceId) REFERENCES dbo.InventoryBalance (Id),
    CONSTRAINT FK_StocktakeLine_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_StocktakeLine_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_StocktakeLine_Location FOREIGN KEY (LocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT CK_StocktakeLine_Status CHECK (Status BETWEEN 1 AND 5),
    CONSTRAINT CK_StocktakeLine_Book CHECK (BookQuantity >= 0),
    CONSTRAINT CK_StocktakeLine_Counted CHECK (CountedQuantity IS NULL OR CountedQuantity >= 0)
);
GO

CREATE INDEX IX_StocktakeLine_Task ON dbo.StocktakeLine (StocktakeTaskId, Status) INCLUDE (MaterialId, LocationId, BookQuantity, CountedQuantity);
-- 差异看板：按差异值排序查。
-- 注意不能做成筛选索引（WHERE VarianceQuantity IS NOT NULL）——
-- SQL Server 不允许筛选条件里出现计算列，只能建普通索引。
CREATE INDEX IX_StocktakeLine_Variance ON dbo.StocktakeLine (VarianceQuantity)
    INCLUDE (MaterialId, LocationId, BookQuantity, CountedQuantity);
GO


/* ============================================================================
   4. 容器（托盘）—— 作业域
   ----------------------------------------------------------------------------
   拆托/组托的载体。一个容器上多个标签，容器本身也有位置。
   Status：1空 2有货 3被任务占用（占用时不允许拆托，否则任务单会指着空托盘）
   ============================================================================ */
CREATE TABLE dbo.Container
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ContainerCode       nvarchar(64)  NOT NULL,
    ContainerType       nvarchar(32)  NOT NULL CONSTRAINT DF_Container_Type DEFAULT(N'PLT'),
    LocationId          bigint        NULL,       -- 当前所在货位（空托盘可能没有）
    Status              tinyint       NOT NULL CONSTRAINT DF_Container_Status DEFAULT(1),
    MaxCapacity         decimal(18,4) NOT NULL CONSTRAINT DF_Container_MaxCapacity DEFAULT(0),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Container_CreatedAt DEFAULT(SYSDATETIME()),
    UpdatedAt           datetime2(3)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Container PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Container_Code UNIQUE (ContainerCode),
    CONSTRAINT FK_Container_Location FOREIGN KEY (LocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT CK_Container_Status CHECK (Status BETWEEN 1 AND 3)
);
GO

CREATE TABLE dbo.ContainerLabel
(
    ContainerId         bigint        NOT NULL,
    LabelId             bigint        NOT NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_ContainerLabel_CreatedAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_ContainerLabel PRIMARY KEY CLUSTERED (ContainerId, LabelId),
    CONSTRAINT FK_ContainerLabel_Container FOREIGN KEY (ContainerId) REFERENCES dbo.Container (Id),
    -- 一个标签同时只能在一个容器上（唯一约束保证）
    CONSTRAINT UQ_ContainerLabel_Label UNIQUE (LabelId),
    CONSTRAINT FK_ContainerLabel_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id)
);
GO


/* ============================================================================
   5. 移库单
   ----------------------------------------------------------------------------
   TransferType：1库内移库（只改货位，不改总量） 2库间调拨（改归属）
   注意：库内移库在流水里表现为「一出一进两条」，
        而不是「一条记录改货位」—— 否则追溯时看不出货曾经移动过。
   Status：1新建 2已完成 3已取消
   ============================================================================ */
CREATE TABLE dbo.TransferOrder
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    TransferNo          nvarchar(32)  NOT NULL,
    TransferType        tinyint       NOT NULL CONSTRAINT DF_TransferOrder_Type DEFAULT(1),
    LabelId             bigint        NOT NULL,
    MaterialId          bigint        NOT NULL,
    Quantity            decimal(18,4) NOT NULL,
    FromWarehouseId     bigint        NOT NULL,
    FromZoneId          bigint        NOT NULL,
    FromLocationId      bigint        NOT NULL,
    ToWarehouseId       bigint        NOT NULL,
    ToZoneId            bigint        NOT NULL,
    ToLocationId        bigint        NOT NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_TransferOrder_Status DEFAULT(1),
    OperatorId          bigint        NULL,
    CompletedAt         datetime2(3)  NULL,
    Remark              nvarchar(200) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_TransferOrder_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_TransferOrder_CreatedBy DEFAULT(N'system'),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_TransferOrder PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_TransferOrder_No UNIQUE (TransferNo),
    CONSTRAINT FK_TransferOrder_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_TransferOrder_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_TransferOrder_FromWarehouse FOREIGN KEY (FromWarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT FK_TransferOrder_FromZone FOREIGN KEY (FromZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT FK_TransferOrder_FromLocation FOREIGN KEY (FromLocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT FK_TransferOrder_ToWarehouse FOREIGN KEY (ToWarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT FK_TransferOrder_ToZone FOREIGN KEY (ToZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT FK_TransferOrder_ToLocation FOREIGN KEY (ToLocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT CK_TransferOrder_Type CHECK (TransferType BETWEEN 1 AND 2),
    CONSTRAINT CK_TransferOrder_Status CHECK (Status BETWEEN 1 AND 3),
    CONSTRAINT CK_TransferOrder_Qty CHECK (Quantity > 0),
    -- 起止货位不能相同，否则是空操作
    CONSTRAINT CK_TransferOrder_Different CHECK (FromLocationId <> ToLocationId)
);
GO


EXEC sp_addextendedproperty N'MS_Description', N'盘点计划（静态/动态、明盘/暗盘）', N'SCHEMA', N'dbo', N'TABLE', N'StocktakePlan';
EXEC sp_addextendedproperty N'MS_Description', N'盘点任务（按库区/货位分派）', N'SCHEMA', N'dbo', N'TABLE', N'StocktakeTask';
EXEC sp_addextendedproperty N'MS_Description', N'盘点明细（差异为计算列）', N'SCHEMA', N'dbo', N'TABLE', N'StocktakeLine';
EXEC sp_addextendedproperty N'MS_Description', N'容器/托盘', N'SCHEMA', N'dbo', N'TABLE', N'Container';
EXEC sp_addextendedproperty N'MS_Description', N'容器-标签关联', N'SCHEMA', N'dbo', N'TABLE', N'ContainerLabel';
EXEC sp_addextendedproperty N'MS_Description', N'移库单', N'SCHEMA', N'dbo', N'TABLE', N'TransferOrder';
GO

PRINT N'05-stocktaking.sql 执行完成：盘点 + 作业域 6 张表';
GO
