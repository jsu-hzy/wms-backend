/* ============================================================================
   04-outbound.sql  ·  出库域（M0 最复杂的一块）
   ----------------------------------------------------------------------------
   业务主线：要料单 → 任务单 → 拣货扫码 → 提交 → 发货 → 接收
   核心规则（来自真实需求，已做通用化）：
     · 要料单按「每行物料」拆成一个任务单
     · 任务单按「物料所在库区」分配给该库区人员
     · 库存不足时整张要料单不生成任务（不允许只满足一部分）
     · 下架策略 = 策略(FIFO/FEFO) × 管控维度(库位/标签) × 强管控开关
     · 发货后库存从实际仓转入「在途虚拟仓」，接收时再扣在途
   ============================================================================ */

:setvar DbName "WmsDb"
USE [$(DbName)];
GO


/* ============================================================================
   1. 要料单（需求来源）
   ----------------------------------------------------------------------------
   Status：1新建 2待拣货 3待发货 4待接收 5部分接收 6已完成 7已取消
   ⚠️ 这个 Status 是「派生值」：由旗下任务单状态汇总而来，
      应用层可以写，任何人都不能手工改（否则父单和子单会永久对不上）。
   ============================================================================ */
CREATE TABLE dbo.RequisitionOrder
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    RequisitionNo       nvarchar(32)  NOT NULL,
    WarehouseId         bigint        NOT NULL,
    RequesterDept       nvarchar(64)  NULL,       -- 需求部门（车间/产线）
    RequesterName       nvarchar(50)  NULL,
    RequiredDate        date          NULL,       -- 需求日期，先到先锁定库存
    Priority            tinyint       NOT NULL CONSTRAINT DF_RequisitionOrder_Priority DEFAULT(2),
                                                  -- 1紧急 2普通 3低
    Status              tinyint       NOT NULL CONSTRAINT DF_RequisitionOrder_Status DEFAULT(1),
    TotalRequestedQty   decimal(18,4) NOT NULL CONSTRAINT DF_RequisitionOrder_Total DEFAULT(0),
    Remark              nvarchar(500) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_RequisitionOrder_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_RequisitionOrder_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_RequisitionOrder PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_RequisitionOrder_No UNIQUE (RequisitionNo),
    CONSTRAINT FK_RequisitionOrder_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT CK_RequisitionOrder_Status CHECK (Status BETWEEN 1 AND 7),
    CONSTRAINT CK_RequisitionOrder_Priority CHECK (Priority BETWEEN 1 AND 3)
);
GO

CREATE INDEX IX_RequisitionOrder_Status ON dbo.RequisitionOrder (Status, RequiredDate, Priority)
    INCLUDE (RequisitionNo) WHERE Status IN (1, 2);
GO


/* ============================================================================
   2. 要料单行
   ============================================================================ */
CREATE TABLE dbo.RequisitionOrderLine
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    RequisitionOrderId  bigint        NOT NULL,
    LineNumber          int           NOT NULL,
    MaterialId          bigint        NOT NULL,
    UnitCode            nvarchar(16)  NOT NULL,
    RequestedQuantity   decimal(18,4) NOT NULL,
    AllocatedQuantity   decimal(18,4) NOT NULL CONSTRAINT DF_RequisitionOrderLine_Allocated DEFAULT(0),
    PickedQuantity      decimal(18,4) NOT NULL CONSTRAINT DF_RequisitionOrderLine_Picked DEFAULT(0),
    ReceivedQuantity    decimal(18,4) NOT NULL CONSTRAINT DF_RequisitionOrderLine_Received DEFAULT(0),
    RequiredDate        date          NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_RequisitionOrderLine_Status DEFAULT(1),
    Remark              nvarchar(200) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_RequisitionOrderLine_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_RequisitionOrderLine PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_RequisitionOrderLine_Order FOREIGN KEY (RequisitionOrderId) REFERENCES dbo.RequisitionOrder (Id),
    CONSTRAINT FK_RequisitionOrderLine_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_RequisitionOrderLine_Unit FOREIGN KEY (UnitCode) REFERENCES dbo.Unit (UnitCode),
    CONSTRAINT UQ_RequisitionOrderLine_No UNIQUE (RequisitionOrderId, LineNumber),
    CONSTRAINT CK_RequisitionOrderLine_Requested CHECK (RequestedQuantity > 0),
    CONSTRAINT CK_RequisitionOrderLine_Allocated CHECK (AllocatedQuantity >= 0 AND AllocatedQuantity <= RequestedQuantity),
    CONSTRAINT CK_RequisitionOrderLine_Picked CHECK (PickedQuantity >= 0 AND PickedQuantity <= RequestedQuantity)
);
GO


/* ============================================================================
   3. 拣货任务单（对应 C# 的 Wms.Domain.Outbound.PickTask）
   ----------------------------------------------------------------------------
   Status：1待领取 2待拣货 3拣货中 4待发货 5待接收 6部分接收 7已完成 8已取消
   ⚠️ 注意和要料单的状态枚举<b>不是同一套</b>：
      要料单的 1 是"新建"，任务单的 1 是"待领取"。
      同一个数字两种含义，是实习项目里真实踩过的坑，所以这里各自独立定义。
   ============================================================================ */
CREATE TABLE dbo.PickTask
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    TaskNo              nvarchar(32)  NOT NULL,
    RequisitionNo       nvarchar(32)  NOT NULL,   -- 冗余单号，便于按单号直接查
    RequisitionOrderLineId bigint      NULL,      -- 冗余自哪个要料行（用于回写汇总）
    WarehouseId         bigint        NOT NULL,
    ZoneId              bigint        NOT NULL,   -- 负责库区：任务按此分派给对应人员
    MaterialId          bigint        NOT NULL,
    UnitCode            nvarchar(16)  NOT NULL,
    RequiredQuantity    decimal(18,4) NOT NULL,   -- 需求数量
    AllocatedQuantity   decimal(18,4) NOT NULL CONSTRAINT DF_PickTask_Allocated DEFAULT(0),
                                                  -- 预留数量（生成任务单时从库存锁定）
    PickedQuantity      decimal(18,4) NOT NULL CONSTRAINT DF_PickTask_Picked DEFAULT(0),
    Status              tinyint       NOT NULL CONSTRAINT DF_PickTask_Status DEFAULT(1),
    OperatorId          bigint        NULL,       -- 领取人
    ClaimedAt           datetime2(3)  NULL,
    SubmittedAt         datetime2(3)  NULL,
    CancelReason        nvarchar(200) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_PickTask_CreatedAt DEFAULT(SYSDATETIME()),
    UpdatedAt           datetime2(3)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_PickTask PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_PickTask_No UNIQUE (TaskNo),
    CONSTRAINT FK_PickTask_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT FK_PickTask_Zone FOREIGN KEY (ZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT FK_PickTask_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_PickTask_Unit FOREIGN KEY (UnitCode) REFERENCES dbo.Unit (UnitCode),
    CONSTRAINT FK_PickTask_Line FOREIGN KEY (RequisitionOrderLineId) REFERENCES dbo.RequisitionOrderLine (Id),
    CONSTRAINT CK_PickTask_Status CHECK (Status BETWEEN 1 AND 8),
    CONSTRAINT CK_PickTask_Allocated CHECK (AllocatedQuantity >= 0 AND AllocatedQuantity <= RequiredQuantity),
    CONSTRAINT CK_PickTask_Picked CHECK (PickedQuantity >= 0 AND PickedQuantity <= RequiredQuantity)
);
GO

-- PDA 首页：按库区拉待领取任务（数据权限靠 ZoneId 过滤，所以索引第一列是 ZoneId）
CREATE INDEX IX_PickTask_Zone_Status ON dbo.PickTask (ZoneId, Status, CreatedAt)
    INCLUDE (TaskNo, MaterialId, RequiredQuantity, PickedQuantity);
GO

-- 要料单状态汇总是高频操作：反查某张要料单下所有任务单
CREATE INDEX IX_PickTask_Requisition ON dbo.PickTask (RequisitionNo, Status);
GO

-- 我的任务（操作员维度）
CREATE INDEX IX_PickTask_Operator ON dbo.PickTask (OperatorId, Status)
    INCLUDE (TaskNo) WHERE OperatorId IS NOT NULL;
GO


/* ============================================================================
   4. 拣货扫码记录
   ----------------------------------------------------------------------------
   为什么要单独记每次扫码（而不是只更新 PickedQuantity）：
     · 追溯：这 10 个是从哪些标签、哪些货位扫的
     · 绩效：某人扫了多少次、失败几次、耗时多少
     · 排错：用户说"我明明扫了"，一查就知道失败原因
   失败的扫描也要记（ScanResult=2），否则永远查不出"为什么拣不出来"。
   ============================================================================ */
CREATE TABLE dbo.PickTaskScan
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    PickTaskId          bigint        NOT NULL,
    LabelId             bigint        NULL,       -- 扫的标签（扫错时可能解析不出）
    LabelCode           nvarchar(64)  NULL,       -- 原始扫码内容，失败时也要留痕
    LocationId          bigint        NULL,
    ScannedQuantity     decimal(18,4) NOT NULL,
    ScanResult          tinyint       NOT NULL CONSTRAINT DF_PickTaskScan_Result DEFAULT(1),
                                                  -- 1成功 2失败
    FailReason          nvarchar(200) NULL,       -- 非目标物料/已过期/非推荐库位/数量已满/重复扫描
    OperatorId          bigint        NULL,
    ScannedAt           datetime2(3)  NOT NULL CONSTRAINT DF_PickTaskScan_ScannedAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_PickTaskScan PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_PickTaskScan_Task FOREIGN KEY (PickTaskId) REFERENCES dbo.PickTask (Id),
    CONSTRAINT FK_PickTaskScan_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_PickTaskScan_Location FOREIGN KEY (LocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT CK_PickTaskScan_Result CHECK (ScanResult BETWEEN 1 AND 2),
    CONSTRAINT CK_PickTaskScan_Qty CHECK (ScannedQuantity > 0)
);
GO

CREATE INDEX IX_PickTaskScan_Task ON dbo.PickTaskScan (PickTaskId, ScannedAt) INCLUDE (LabelId, ScannedQuantity, ScanResult);
-- 失败原因统计（分析"哪种错误最常见"）
CREATE INDEX IX_PickTaskScan_Failed ON dbo.PickTaskScan (FailReason, ScannedAt) WHERE ScanResult = 2;
GO


/* ============================================================================
   5. 发货单
   ----------------------------------------------------------------------------
   业务规则：一张发货单下的所有拣货单，收货库位必须一致（应用层校验）。
   Status：1新建 2已装车 3已发出 4已接收 5已取消
   ============================================================================ */
CREATE TABLE dbo.ShipmentOrder
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ShipmentNo          nvarchar(32)  NOT NULL,
    WarehouseId         bigint        NOT NULL,   -- 发货仓
    TargetWarehouseId   bigint        NOT NULL,   -- 收货仓（在途去向）
    Status              tinyint       NOT NULL CONSTRAINT DF_ShipmentOrder_Status DEFAULT(1),
    VehicleNo           nvarchar(32)  NULL,
    ShippedAt           datetime2(3)  NULL,
    OperatorId          bigint        NULL,
    Remark              nvarchar(500) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_ShipmentOrder_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_ShipmentOrder PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_ShipmentOrder_No UNIQUE (ShipmentNo),
    CONSTRAINT FK_ShipmentOrder_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT FK_ShipmentOrder_TargetWarehouse FOREIGN KEY (TargetWarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT CK_ShipmentOrder_Status CHECK (Status BETWEEN 1 AND 5),
    -- 发货仓和收货仓不能是同一个（发给自己没有业务意义，通常是配置错了）
    CONSTRAINT CK_ShipmentOrder_DifferentWarehouse CHECK (WarehouseId <> TargetWarehouseId)
);
GO

-- 发货单与拣货单的关联（一张发货单装多个拣货单）
CREATE TABLE dbo.ShipmentOrderLine
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ShipmentOrderId     bigint        NOT NULL,
    PickTaskId          bigint        NOT NULL,
    ShippedQuantity     decimal(18,4) NOT NULL,
    CONSTRAINT PK_ShipmentOrderLine PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_ShipmentOrderLine_Order FOREIGN KEY (ShipmentOrderId) REFERENCES dbo.ShipmentOrder (Id),
    CONSTRAINT FK_ShipmentOrderLine_Task FOREIGN KEY (PickTaskId) REFERENCES dbo.PickTask (Id),
    CONSTRAINT UQ_ShipmentOrderLine UNIQUE (ShipmentOrderId, PickTaskId),
    CONSTRAINT CK_ShipmentOrderLine_Qty CHECK (ShippedQuantity > 0)
);
GO


/* ============================================================================
   6. 接收记录
   ----------------------------------------------------------------------------
   一次发货可能分多次接收（部分接收），所以是独立表而不是发货单上的一个字段。
   接收时扣减「在途虚拟仓」的库存。
   ============================================================================ */
CREATE TABLE dbo.ShipmentReceipt
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ReceiptRecordNo     nvarchar(32)  NOT NULL,
    ShipmentOrderId     bigint        NOT NULL,
    ShippedQuantity     decimal(18,4) NOT NULL,   -- 该发货单总发出量
    ReceivedQuantity    decimal(18,4) NOT NULL,   -- 本次接收量
    ReceiverId          bigint        NULL,
    ReceivedAt          datetime2(3)  NOT NULL CONSTRAINT DF_ShipmentReceipt_ReceivedAt DEFAULT(SYSDATETIME()),
    Remark              nvarchar(200) NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_ShipmentReceipt PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_ShipmentReceipt_No UNIQUE (ReceiptRecordNo),
    CONSTRAINT FK_ShipmentReceipt_Order FOREIGN KEY (ShipmentOrderId) REFERENCES dbo.ShipmentOrder (Id),
    CONSTRAINT CK_ShipmentReceipt_Qty CHECK (ReceivedQuantity > 0)
);
GO

CREATE INDEX IX_ShipmentReceipt_Order ON dbo.ShipmentReceipt (ShipmentOrderId, ReceivedAt);
GO


/* ============================================================================
   7. 下架策略配置
   ----------------------------------------------------------------------------
   策略 = 排序方式 × 管控维度 × 是否强管控
     StrategyType     1=FIFO（先入先出，按上架时间）  2=FEFO（先到期先出，按有效期）
     ControlDimension 1=库位（推荐整个货位）         2=标签（推荐到具体标签）
     StrongControl    1=强管控（扫错就拦）           0=弱管控（只提示不拦）
   一个仓库一套策略（唯一约束）；需要更细可按物料分类扩展。
   ============================================================================ */
CREATE TABLE dbo.OutboundStrategy
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    WarehouseId         bigint        NOT NULL,
    StrategyType        tinyint       NOT NULL CONSTRAINT DF_OutboundStrategy_Type DEFAULT(1),
    ControlDimension    tinyint       NOT NULL CONSTRAINT DF_OutboundStrategy_Dimension DEFAULT(1),
    StrongControl       bit           NOT NULL CONSTRAINT DF_OutboundStrategy_Strong DEFAULT(1),
    IsActive            bit           NOT NULL CONSTRAINT DF_OutboundStrategy_IsActive DEFAULT(1),
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_OutboundStrategy_CreatedAt DEFAULT(SYSDATETIME()),
    UpdatedAt           datetime2(3)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_OutboundStrategy PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_OutboundStrategy_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT UQ_OutboundStrategy_Warehouse UNIQUE (WarehouseId),
    CONSTRAINT CK_OutboundStrategy_Type CHECK (StrategyType BETWEEN 1 AND 2),
    CONSTRAINT CK_OutboundStrategy_Dimension CHECK (ControlDimension BETWEEN 1 AND 2),
    -- FEFO 依赖效期，如果物料不管效期，配了 FEFO 也选不出货 —— 这条在应用层校验
    CONSTRAINT CK_OutboundStrategy_Combo CHECK (StrategyType IN (1,2) AND ControlDimension IN (1,2))
);
GO


EXEC sp_addextendedproperty N'MS_Description', N'要料单（Status 为派生值，由任务单汇总）', N'SCHEMA', N'dbo', N'TABLE', N'RequisitionOrder';
EXEC sp_addextendedproperty N'MS_Description', N'要料单行', N'SCHEMA', N'dbo', N'TABLE', N'RequisitionOrderLine';
EXEC sp_addextendedproperty N'MS_Description', N'拣货任务单', N'SCHEMA', N'dbo', N'TABLE', N'PickTask';
EXEC sp_addextendedproperty N'MS_Description', N'拣货扫码记录（含失败扫描）', N'SCHEMA', N'dbo', N'TABLE', N'PickTaskScan';
EXEC sp_addextendedproperty N'MS_Description', N'发货单', N'SCHEMA', N'dbo', N'TABLE', N'ShipmentOrder';
EXEC sp_addextendedproperty N'MS_Description', N'发货单-拣货单关联', N'SCHEMA', N'dbo', N'TABLE', N'ShipmentOrderLine';
EXEC sp_addextendedproperty N'MS_Description', N'接收记录（支持部分接收）', N'SCHEMA', N'dbo', N'TABLE', N'ShipmentReceipt';
EXEC sp_addextendedproperty N'MS_Description', N'下架策略配置', N'SCHEMA', N'dbo', N'TABLE', N'OutboundStrategy';
GO

PRINT N'04-outbound.sql 执行完成：出库域 8 张表';
GO
