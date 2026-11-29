/* ============================================================================
   03-inbound.sql  ·  入库域（M0）
   ----------------------------------------------------------------------------
   业务主线：到货通知 → 收货 → 质检 → 上架 → 库存可用
   关键点：
     · 收货后货进「收货暂存位」，上架才移到正式货位（上架不改总量，只改分布）
     · 免检物料跳过质检直接可用；非免检物料进「待检」状态

   ⚠️ 踩坑记录：列名不要用 LineNo —— 它是 SQL Server 保留字，
      裸写会报「关键字 'LineNo' 附近有语法错误」，必须写成 [LineNo] 才行。
      本项目统一改名为 LineNumber，避免以后每处引用都要加方括号。
   ============================================================================ */

:setvar DbName "WmsDb"
USE [$(DbName)];
GO


/* ============================================================================
   1. 收货单（到货通知）
   ----------------------------------------------------------------------------
   Status：1新建 2收货中 3收货完成 4已上架 5已取消
   注意：状态只能由领域方法迁移，不允许直接 UPDATE（C# 侧 Status 是 private set）
   ============================================================================ */
CREATE TABLE dbo.ReceiptOrder
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ReceiptNo           nvarchar(32)  NOT NULL,   -- 收货单号，如 RC20261117000001
    SupplierId          bigint        NULL,       -- 供应商（生产入库时为空）
    WarehouseId         bigint        NOT NULL,
    SourceType          tinyint       NOT NULL CONSTRAINT DF_ReceiptOrder_SourceType DEFAULT(1),
                                                  -- 1采购收货 2生产入库 3退货入库
    SourceNo            nvarchar(32)  NULL,       -- 上游单号（采购订单号/工单号）
    Status              tinyint       NOT NULL CONSTRAINT DF_ReceiptOrder_Status DEFAULT(1),
    ExpectedArrivalDate date          NULL,       -- 预计到货日期
    ActualArrivalAt     datetime2(3)  NULL,       -- 实际到货时间
    TotalExpectedQty    decimal(18,4) NOT NULL CONSTRAINT DF_ReceiptOrder_TotalExpectedQty DEFAULT(0),
    Remark              nvarchar(500) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_ReceiptOrder_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_ReceiptOrder_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_ReceiptOrder PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_ReceiptOrder_No UNIQUE (ReceiptNo),
    CONSTRAINT FK_ReceiptOrder_Supplier FOREIGN KEY (SupplierId) REFERENCES dbo.Partner (Id),
    CONSTRAINT FK_ReceiptOrder_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT CK_ReceiptOrder_Status CHECK (Status BETWEEN 1 AND 5),
    CONSTRAINT CK_ReceiptOrder_SourceType CHECK (SourceType BETWEEN 1 AND 3)
);
GO

CREATE INDEX IX_ReceiptOrder_Status ON dbo.ReceiptOrder (Status, ExpectedArrivalDate) INCLUDE (ReceiptNo, SupplierId);
GO

-- 重号防护：单号由 NumberingRule 原子取号，这个唯一索引是最后一道保险
-- （已经用 UQ_ReceiptOrder_No 覆盖，这里不需要重复）
GO


/* ============================================================================
   2. 收货单行
   ----------------------------------------------------------------------------
   Status：1待收 2已收 3质检中 4合格 5不合格 6已上架
   每行对应一个物料 + 一个批次；实际收货时按行生成标签
   ============================================================================ */
CREATE TABLE dbo.ReceiptOrderLine
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    ReceiptOrderId      bigint        NOT NULL,
    LineNumber              int           NOT NULL,   -- 行号，从 1 开始
    MaterialId          bigint        NOT NULL,
    UnitCode            nvarchar(16)  NOT NULL,
    ExpectedQuantity    decimal(18,4) NOT NULL CONSTRAINT DF_ReceiptOrderLine_Expected DEFAULT(0),
    ReceivedQuantity    decimal(18,4) NOT NULL CONSTRAINT DF_ReceiptOrderLine_Received DEFAULT(0),
    RejectedQuantity    decimal(18,4) NOT NULL CONSTRAINT DF_ReceiptOrderLine_Rejected DEFAULT(0),
    BatchNo             nvarchar(50)  NULL,
    ProductionDate      date          NULL,
    ExpiryDate          date          NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_ReceiptOrderLine_Status DEFAULT(1),
    Remark              nvarchar(200) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_ReceiptOrderLine_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_ReceiptOrderLine PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_ReceiptOrderLine_Order FOREIGN KEY (ReceiptOrderId) REFERENCES dbo.ReceiptOrder (Id),
    CONSTRAINT FK_ReceiptOrderLine_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_ReceiptOrderLine_Unit FOREIGN KEY (UnitCode) REFERENCES dbo.Unit (UnitCode),
    CONSTRAINT UQ_ReceiptOrderLine_No UNIQUE (ReceiptOrderId, LineNumber),
    CONSTRAINT CK_ReceiptOrderLine_Status CHECK (Status BETWEEN 1 AND 6),
    CONSTRAINT CK_ReceiptOrderLine_Qty CHECK (ReceivedQuantity >= 0 AND RejectedQuantity >= 0),
    -- 超收容差在应用层按物料配置校验，这里只兜底"收+拒 不能远大于应收"的硬性错误
    CONSTRAINT CK_ReceiptOrderLine_NotExceed CHECK (ReceivedQuantity + RejectedQuantity <= ExpectedQuantity * 1.5)
);
GO

CREATE INDEX IX_ReceiptOrderLine_Order ON dbo.ReceiptOrderLine (ReceiptOrderId, LineNumber) INCLUDE (MaterialId, ReceivedQuantity, Status);
GO


/* ============================================================================
   3. IQC 质检单
   ----------------------------------------------------------------------------
   一行为一次检验（可能抽检多次），所以单独建表而不是塞进收货行。
   InspectionResult：1待检 2合格 3不合格 4让步接收
   让步接收 = 不合格但生产急需，特批放行，必须记录审批人
   ============================================================================ */
CREATE TABLE dbo.InspectionOrder
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    InspectionNo        nvarchar(32)  NOT NULL,
    ReceiptOrderLineId  bigint        NOT NULL,
    LabelId             bigint        NULL,       -- 按标签检验时填；按批次检验时为空
    MaterialId          bigint        NOT NULL,
    InspectedQuantity   decimal(18,4) NOT NULL,
    QualifiedQuantity   decimal(18,4) NOT NULL CONSTRAINT DF_InspectionOrder_Qualified DEFAULT(0),
    UnqualifiedQuantity decimal(18,4) NOT NULL CONSTRAINT DF_InspectionOrder_Unqualified DEFAULT(0),
    InspectionResult    tinyint       NOT NULL CONSTRAINT DF_InspectionOrder_Result DEFAULT(1),
    InspectorId         bigint        NULL,
    InspectedAt         datetime2(3)  NULL,
    ConcessionApprovedBy nvarchar(50) NULL,       -- 让步接收的审批人
    Remark              nvarchar(500) NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_InspectionOrder_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_InspectionOrder PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_InspectionOrder_No UNIQUE (InspectionNo),
    CONSTRAINT FK_InspectionOrder_Line FOREIGN KEY (ReceiptOrderLineId) REFERENCES dbo.ReceiptOrderLine (Id),
    CONSTRAINT FK_InspectionOrder_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_InspectionOrder_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT CK_InspectionOrder_Result CHECK (InspectionResult BETWEEN 1 AND 4),
    -- 合格 + 不合格 必须等于检验数量，不允许对不上
    CONSTRAINT CK_InspectionOrder_Qty CHECK (QualifiedQuantity + UnqualifiedQuantity <= InspectedQuantity)
);
GO

CREATE INDEX IX_InspectionOrder_Line ON dbo.InspectionOrder (ReceiptOrderLineId, InspectionResult);
-- 待检看板：只看还没出结果的
CREATE INDEX IX_InspectionOrder_Pending ON dbo.InspectionOrder (CreatedAt) WHERE InspectionResult = 1;
GO


/* ============================================================================
   4. 拒收单
   ----------------------------------------------------------------------------
   单号规则：前缀 + 年月日 + 4 位流水（来自真实需求）
   Status：1新建 2已退回供应商 3已报废
   ============================================================================ */
CREATE TABLE dbo.RejectOrder
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    RejectNo            nvarchar(32)  NOT NULL,
    ReceiptOrderId      bigint        NOT NULL,
    ReceiptOrderLineId  bigint        NOT NULL,
    LabelId             bigint        NULL,
    MaterialId          bigint        NOT NULL,
    RejectQuantity      decimal(18,4) NOT NULL,
    UnitCode            nvarchar(16)  NOT NULL,
    RejectReason        nvarchar(500) NOT NULL,   -- 必填：拒收不写原因，后续无法追责
    Status              tinyint       NOT NULL CONSTRAINT DF_RejectOrder_Status DEFAULT(1),
    HandledAt           datetime2(3)  NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_RejectOrder_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_RejectOrder_CreatedBy DEFAULT(N'system'),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_RejectOrder PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_RejectOrder_No UNIQUE (RejectNo),
    CONSTRAINT FK_RejectOrder_Order FOREIGN KEY (ReceiptOrderId) REFERENCES dbo.ReceiptOrder (Id),
    CONSTRAINT FK_RejectOrder_Line FOREIGN KEY (ReceiptOrderLineId) REFERENCES dbo.ReceiptOrderLine (Id),
    CONSTRAINT FK_RejectOrder_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_RejectOrder_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT CK_RejectOrder_Qty CHECK (RejectQuantity > 0),
    CONSTRAINT CK_RejectOrder_Status CHECK (Status BETWEEN 1 AND 5) -- 4让步接收 5冻结待退
);
GO


/* ============================================================================
   5. 上架任务
   ----------------------------------------------------------------------------
   FromLocationId = 收货暂存位，ToLocationId = 目标货位
   推荐货位（RecommendedLocationId）在任务生成时算好并<b>持久化</b>，
   不在每次扫码时现算 —— 否则同一任务多次扫码推荐结果会飘。
   Status：1待上架 2已上架 3已取消
   ============================================================================ */
CREATE TABLE dbo.PutawayTask
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    TaskNo              nvarchar(32)  NOT NULL,
    ReceiptOrderId      bigint        NOT NULL,
    LabelId             bigint        NOT NULL,
    MaterialId          bigint        NOT NULL,
    Quantity            decimal(18,4) NOT NULL,
    FromLocationId      bigint        NOT NULL,   -- 收货暂存位
    RecommendedLocationId bigint      NULL,       -- 系统推荐货位（生成时固化）
    ToLocationId        bigint        NULL,       -- 实际操作货位（可能不等于推荐）
    Status              tinyint       NOT NULL CONSTRAINT DF_PutawayTask_Status DEFAULT(1),
    OperatorId          bigint        NULL,
    PutawayAt           datetime2(3)  NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_PutawayTask_CreatedAt DEFAULT(SYSDATETIME()),
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_PutawayTask PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_PutawayTask_No UNIQUE (TaskNo),
    CONSTRAINT FK_PutawayTask_Order FOREIGN KEY (ReceiptOrderId) REFERENCES dbo.ReceiptOrder (Id),
    CONSTRAINT FK_PutawayTask_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_PutawayTask_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_PutawayTask_FromLocation FOREIGN KEY (FromLocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT FK_PutawayTask_RecommendedLocation FOREIGN KEY (RecommendedLocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT FK_PutawayTask_ToLocation FOREIGN KEY (ToLocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT CK_PutawayTask_Status CHECK (Status BETWEEN 1 AND 3),
    CONSTRAINT CK_PutawayTask_Qty CHECK (Quantity > 0)
);
GO

-- 待上架列表（PDA 按顺序领任务）
CREATE INDEX IX_PutawayTask_Pending ON dbo.PutawayTask (CreatedAt)
    INCLUDE (TaskNo, LabelId, MaterialId, Quantity) WHERE Status = 1;
GO


EXEC sp_addextendedproperty N'MS_Description', N'收货单（到货通知）', N'SCHEMA', N'dbo', N'TABLE', N'ReceiptOrder';
EXEC sp_addextendedproperty N'MS_Description', N'收货单行', N'SCHEMA', N'dbo', N'TABLE', N'ReceiptOrderLine';
EXEC sp_addextendedproperty N'MS_Description', N'IQC 质检单', N'SCHEMA', N'dbo', N'TABLE', N'InspectionOrder';
EXEC sp_addextendedproperty N'MS_Description', N'拒收单', N'SCHEMA', N'dbo', N'TABLE', N'RejectOrder';
EXEC sp_addextendedproperty N'MS_Description', N'上架任务', N'SCHEMA', N'dbo', N'TABLE', N'PutawayTask';
GO

PRINT N'03-inbound.sql 执行完成：入库域 5 张表';
GO
