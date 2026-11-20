/* ============================================================================
   02-inventory.sql  ·  标签 + 库存域（M0 核心）
   ----------------------------------------------------------------------------
   为什么把「标签」放在库存域：
   标签（License Plate / LPN）是库存的唯一身份证。本项目约定：
     · 每一条库存余额都必须挂在一个标签上（LabelId NOT NULL）
     · 标签管「这堆货是什么」，余额管「这堆货现在在哪、有多少」
   把两者分开，是因为同一标签的货可能被移到多个货位（部分移库/拆托），
   数量必须由余额承载，标签只承载身份与来源。

   执行顺序：01 → 02(本文件) → 03 → 04 → 05 → 06
   ============================================================================ */

:setvar DbName "WmsDb"
USE [$(DbName)];
GO


/* ============================================================================
   1. 标签（库存最小管理单元）
   ----------------------------------------------------------------------------
   InitialQuantity 是「收货时的原始数量」，写入后永不修改，用于追溯；
   当前数量看 InventoryBalance.OnHand。
   两者语义不同，所以字段名要能区分，不能都叫 Quantity。
   ============================================================================ */
CREATE TABLE dbo.Label
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    LabelCode           nvarchar(64)  NOT NULL,   -- 标签码（条码内容），全局唯一
    MaterialId          bigint        NOT NULL,
    BatchNo             nvarchar(50)  NULL,       -- 不管批次的物料为 NULL
    InitialQuantity     decimal(18,4) NOT NULL,   -- 收货时的原始数量，不可变
    UnitCode            nvarchar(16)  NOT NULL,
    ProductionDate      date          NULL,       -- 生产日期
    ExpiryDate          date          NULL,       -- 有效期至，FEFO 策略依赖它
    SupplierId          bigint        NULL,
    SourceType          tinyint       NOT NULL,   -- 来源类型：1采购收货 2生产入库 3退货入库 4拆托生成
    SourceNo            nvarchar(32)  NULL,       -- 来源单号（弱引用，不建外键，避免跨域强耦合）
    LabelStatus         tinyint       NOT NULL CONSTRAINT DF_Label_Status DEFAULT(1),
                                                  -- 1正常 2已用尽 3作废
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_Label_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_Label_CreatedBy DEFAULT(N'system'),
    UpdatedAt           datetime2(3)  NULL,
    UpdatedBy           nvarchar(50)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_Label PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Label_Code UNIQUE (LabelCode),
    CONSTRAINT FK_Label_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_Label_Unit FOREIGN KEY (UnitCode) REFERENCES dbo.Unit (UnitCode),
    CONSTRAINT FK_Label_Supplier FOREIGN KEY (SupplierId) REFERENCES dbo.Partner (Id),
    CONSTRAINT CK_Label_InitialQuantity CHECK (InitialQuantity > 0),
    CONSTRAINT CK_Label_Status CHECK (LabelStatus BETWEEN 1 AND 3),
    -- 效期必须晚于生产日期，这类脏数据一旦进库，FEFO 排序会全乱
    CONSTRAINT CK_Label_Date CHECK (ExpiryDate IS NULL OR ProductionDate IS NULL OR ExpiryDate > ProductionDate)
);
GO

-- FEFO 推荐用：按物料找最接近过期的标签
CREATE INDEX IX_Label_Material_Expiry ON dbo.Label (MaterialId, ExpiryDate)
    INCLUDE (BatchNo, LabelStatus) WHERE LabelStatus = 1;
GO

-- 追溯用：按批次反查标签
CREATE INDEX IX_Label_Batch ON dbo.Label (MaterialId, BatchNo) WHERE BatchNo IS NOT NULL;
GO


/* ============================================================================
   2. 库存余额（全系统最核心的表）
   ----------------------------------------------------------------------------
   三个数量口径，一次定死：
     OnHand    现存量  物理上有多少        ← 收货/出库/盘点会改
     Allocated 分配量  被单据占用未出库    ← 任务单生成时占用
     Frozen    冻结量  质量或人工锁定      ← IQC 不合格时冻结
     Available 可用量 = OnHand - Allocated - Frozen   ← 不存字段，查询时算

   为什么 Available 不存字段：存了就要在每个改动点同步，漏一处就永久错位且不报错。

   为什么冗余 MaterialId / BatchNo / WarehouseId / ZoneId：
   库存查询是最高频请求，全走 join 性能不可接受；
   这四个值从 Label / Location 推导且不会变（变了就是移库，由移库逻辑统一改），
   所以冗余是安全的。
   ============================================================================ */
CREATE TABLE dbo.InventoryBalance
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    LabelId             bigint        NOT NULL,   -- 必填：本项目不允许"无标签库存"
    MaterialId          bigint        NOT NULL,   -- 冗余自 Label
    BatchNo             nvarchar(50)  NULL,       -- 冗余自 Label
    WarehouseId         bigint        NOT NULL,   -- 冗余自 Location
    ZoneId              bigint        NOT NULL,   -- 冗余自 Location
    LocationId          bigint        NOT NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_InventoryBalance_Status DEFAULT(1),
                                                  -- 1可用 2待检 3冻结 4在途
    OnHand              decimal(18,4) NOT NULL CONSTRAINT DF_InventoryBalance_OnHand DEFAULT(0),
    Allocated           decimal(18,4) NOT NULL CONSTRAINT DF_InventoryBalance_Allocated DEFAULT(0),
    Frozen              decimal(18,4) NOT NULL CONSTRAINT DF_InventoryBalance_Frozen DEFAULT(0),
    ExpiryDate          date          NULL,       -- 冗余自 Label，FEFO 排序用
    InboundAt           datetime2(3)  NOT NULL CONSTRAINT DF_InventoryBalance_InboundAt DEFAULT(SYSDATETIME()),
                                                  -- 上架时间，FIFO 排序用
    RowVersion          rowversion    NOT NULL,   -- 乐观并发令牌：两人同时扣同一条库存，后提交的被拒
    CONSTRAINT PK_InventoryBalance PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_InventoryBalance_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT FK_InventoryBalance_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_InventoryBalance_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id),
    CONSTRAINT FK_InventoryBalance_Zone FOREIGN KEY (ZoneId) REFERENCES dbo.Zone (Id),
    CONSTRAINT FK_InventoryBalance_Location FOREIGN KEY (LocationId) REFERENCES dbo.Location (Id),
    CONSTRAINT CK_InventoryBalance_Status CHECK (Status BETWEEN 1 AND 4),
    -- 数量不能为负。注意：这里拦的是"写进库的负数"，
    -- 并发导致的超卖要在应用层用条件更新拦（见文档 §5.4）
    CONSTRAINT CK_InventoryBalance_NonNegative CHECK (OnHand >= 0 AND Allocated >= 0 AND Frozen >= 0),
    CONSTRAINT CK_InventoryBalance_AllocatedNotExceed CHECK (Allocated + Frozen <= OnHand)
);
GO

-- 一个标签在某货位某状态下只能有一条余额记录（这是幂等的基础）
CREATE UNIQUE INDEX UQ_InventoryBalance_Label_Location_Status
    ON dbo.InventoryBalance (LabelId, LocationId, Status);
GO

-- 覆盖索引：库存查询（按物料+仓库）不回表
CREATE INDEX IX_InventoryBalance_Material
    ON dbo.InventoryBalance (MaterialId, WarehouseId, Status)
    INCLUDE (OnHand, Allocated, Frozen, LocationId, BatchNo, ExpiryDate);
GO

-- 上架推荐 / 库位利用率：按货位汇总
CREATE INDEX IX_InventoryBalance_Location
    ON dbo.InventoryBalance (LocationId, Status) INCLUDE (MaterialId, OnHand);
GO

-- FEFO 拣货推荐：同物料按效期排序
CREATE INDEX IX_InventoryBalance_Fefo
    ON dbo.InventoryBalance (MaterialId, ExpiryDate, InboundAt)
    INCLUDE (LocationId, OnHand, Allocated)
    WHERE Status = 1 AND ExpiryDate IS NOT NULL;
GO


/* ============================================================================
   3. 库存流水（唯一真相，只增不改不删）
   ----------------------------------------------------------------------------
   聚集索引刻意放在 OccurredAt 而不是 Id：
     · 流水表是"追尾写入 + 按时间范围查询"，聚集索引按时间更贴合访问模式；
     · 更重要的是 —— SQL Server 分区要求分区列必须包含在聚集索引里。
       现在这样建，将来按月分区只需加分区函数，不用重建表。

   主键改成 NONCLUSTERED，避免和聚集索引冲突。
   ============================================================================ */
CREATE TABLE dbo.InventoryTransaction
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    BalanceId           bigint        NULL,       -- 关联余额行；余额被清理后仍保留流水
    LabelId             bigint        NOT NULL,
    MaterialId          bigint        NOT NULL,
    WarehouseId         bigint        NOT NULL,
    ZoneId              bigint        NOT NULL,
    LocationId          bigint        NOT NULL,
    BatchNo             nvarchar(50)  NULL,
    MoveType            tinyint       NOT NULL,   -- 1收货 2上架 3质检放行 4拣货出库 5转在途 6接收 7拒收 8盘点调整 9移库 10冻结 11解冻
    QuantityDelta       decimal(18,4) NOT NULL,   -- 带符号：正=增 负=减
    BeforeOnHand        decimal(18,4) NOT NULL,   -- 变动前数量（快照，便于还原"怎么变成这样的"）
    AfterOnHand         decimal(18,4) NOT NULL,
    SourceType          tinyint       NOT NULL,   -- 来源单据类型
    SourceNo            nvarchar(32)  NOT NULL,   -- 来源单号
    SourceLineNo        int           NULL,       -- 来源行号
    OperatorId          bigint        NULL,
    OccurredAt          datetime2(3)  NOT NULL CONSTRAINT DF_InventoryTransaction_OccurredAt DEFAULT(SYSDATETIME()),
    Remark              nvarchar(200) NULL,
    CONSTRAINT PK_InventoryTransaction PRIMARY KEY NONCLUSTERED (Id),
    CONSTRAINT CK_InventoryTransaction_MoveType CHECK (MoveType BETWEEN 1 AND 11),
    CONSTRAINT CK_InventoryTransaction_DeltaNotZero CHECK (QuantityDelta <> 0),
    -- 变动前后必须能对上：这是流水自洽的基本要求，写错立刻被数据库拦住
    CONSTRAINT CK_InventoryTransaction_Consistency CHECK (BeforeOnHand + QuantityDelta = AfterOnHand)
);
GO

CREATE CLUSTERED INDEX CIX_InventoryTransaction_OccurredAt
    ON dbo.InventoryTransaction (OccurredAt, Id);
GO

-- 物料追溯：某个物料某段时间的进出
CREATE INDEX IX_InventoryTransaction_Material
    ON dbo.InventoryTransaction (MaterialId, OccurredAt DESC) INCLUDE (QuantityDelta, MoveType);
GO

-- 单据反查：这张拣货单动了哪些库存
CREATE INDEX IX_InventoryTransaction_Source
    ON dbo.InventoryTransaction (SourceType, SourceNo) INCLUDE (LabelId, QuantityDelta, OccurredAt);
GO

-- 标签全生命周期追溯
CREATE INDEX IX_InventoryTransaction_Label
    ON dbo.InventoryTransaction (LabelId, OccurredAt);
GO


/* ============================================================================
   4. 库存分配（预留）记录
   ----------------------------------------------------------------------------
   InventoryBalance.Allocated 只是个汇总数字，
   这张表记录「谁占用了多少」，用于：
     · 任务单取消时精确释放（而不是释放错数量）
     · 排查"这批货为什么分配不出去"—— 一查就知道被哪张单占着
   ============================================================================ */
CREATE TABLE dbo.InventoryAllocation
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    BalanceId           bigint        NOT NULL,
    LabelId             bigint        NOT NULL,
    Quantity            decimal(18,4) NOT NULL,   -- 分配数量
    ConsumedQuantity    decimal(18,4) NOT NULL CONSTRAINT DF_InventoryAllocation_Consumed DEFAULT(0),
                                                  -- 已出库消耗量
    SourceType          tinyint       NOT NULL,   -- 占用来源：1拣货任务单
    SourceNo            nvarchar(32)  NOT NULL,
    SourceLineNo        int           NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_InventoryAllocation_Status DEFAULT(1),
                                                  -- 1占用中 2已释放 3已全部消耗
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_InventoryAllocation_CreatedAt DEFAULT(SYSDATETIME()),
    CreatedBy           nvarchar(50)  NOT NULL CONSTRAINT DF_InventoryAllocation_CreatedBy DEFAULT(N'system'),
    ReleasedAt          datetime2(3)  NULL,
    RowVersion          rowversion    NOT NULL,
    CONSTRAINT PK_InventoryAllocation PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_InventoryAllocation_Balance FOREIGN KEY (BalanceId) REFERENCES dbo.InventoryBalance (Id),
    CONSTRAINT FK_InventoryAllocation_Label FOREIGN KEY (LabelId) REFERENCES dbo.Label (Id),
    CONSTRAINT CK_InventoryAllocation_Quantity CHECK (Quantity > 0),
    CONSTRAINT CK_InventoryAllocation_Consumed CHECK (ConsumedQuantity >= 0 AND ConsumedQuantity <= Quantity),
    CONSTRAINT CK_InventoryAllocation_Status CHECK (Status BETWEEN 1 AND 3)
);
GO

CREATE INDEX IX_InventoryAllocation_Source ON dbo.InventoryAllocation (SourceType, SourceNo) INCLUDE (LabelId, Quantity, Status);
CREATE INDEX IX_InventoryAllocation_Active ON dbo.InventoryAllocation (BalanceId, Status) WHERE Status = 1;
GO


/* ============================================================================
   5. 库存快照（日结）
   ----------------------------------------------------------------------------
   用途：报表按月看走势时，不用扫上亿行流水。
   每天凌晨生成前一天的快照，报表查快照表。
   ============================================================================ */
CREATE TABLE dbo.InventorySnapshot
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    SnapshotDate        date          NOT NULL,
    MaterialId          bigint        NOT NULL,
    WarehouseId         bigint        NOT NULL,
    OnHand              decimal(18,4) NOT NULL,
    Allocated           decimal(18,4) NOT NULL,
    Frozen              decimal(18,4) NOT NULL,
    CreatedAt           datetime2(3)  NOT NULL CONSTRAINT DF_InventorySnapshot_CreatedAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_InventorySnapshot PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_InventorySnapshot_Material FOREIGN KEY (MaterialId) REFERENCES dbo.Material (Id),
    CONSTRAINT FK_InventorySnapshot_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse (Id)
);
GO

CREATE UNIQUE INDEX UQ_InventorySnapshot_Date_Material
    ON dbo.InventorySnapshot (SnapshotDate, MaterialId, WarehouseId);
GO


/* ============================================================================
   6. Outbox 事件发件箱
   ----------------------------------------------------------------------------
   解决的问题：业务数据和事件必须同一事务提交。
   直接 Publish 会导致「事务回滚了但事件已发出」，下游已经动了。
   做法：事件先落这张表（与业务同一事务），后台 Job 扫表投递，成功标记。
   ============================================================================ */
CREATE TABLE dbo.OutboxMessage
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    EventType           nvarchar(200) NOT NULL,   -- 事件类型全名，用于反序列化
    Payload             nvarchar(max) NOT NULL,   -- JSON
    OccurredAt          datetime2(3)  NOT NULL,
    Status              tinyint       NOT NULL CONSTRAINT DF_OutboxMessage_Status DEFAULT(0),
                                                  -- 0待投递 1已投递 2死信
    RetryCount          int           NOT NULL CONSTRAINT DF_OutboxMessage_RetryCount DEFAULT(0),
    ProcessedAt         datetime2(3)  NULL,
    LastError           nvarchar(1000) NULL,
    CONSTRAINT PK_OutboxMessage PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT CK_OutboxMessage_Status CHECK (Status BETWEEN 0 AND 2)
);
GO

-- 后台 Job 只扫待投递的，用筛选索引避免全表扫
CREATE INDEX IX_OutboxMessage_Pending ON dbo.OutboxMessage (OccurredAt)
    INCLUDE (EventType) WHERE Status = 0;
GO


/* ============================================================================
   7. 审计日志
   ----------------------------------------------------------------------------
   制造业客户审核（如 IATF16949）会查「谁在什么时候改了哪个单据的哪个字段」。
   没有这张表，出问题只能靠猜。
   ============================================================================ */
CREATE TABLE dbo.AuditLog
(
    Id                  bigint IDENTITY(1,1) NOT NULL,
    EntityName          nvarchar(100) NOT NULL,   -- 表名/实体名
    EntityId            nvarchar(64)  NOT NULL,   -- 主键值
    ActionType          tinyint       NOT NULL,   -- 1新增 2修改 3删除
    OldValue            nvarchar(max) NULL,       -- JSON
    NewValue            nvarchar(max) NULL,       -- JSON
    OperatorId          bigint        NULL,
    OperatorName        nvarchar(50)  NULL,
    IpAddress           nvarchar(64)  NULL,
    OccurredAt          datetime2(3)  NOT NULL CONSTRAINT DF_AuditLog_OccurredAt DEFAULT(SYSDATETIME()),
    CONSTRAINT PK_AuditLog PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT CK_AuditLog_ActionType CHECK (ActionType BETWEEN 1 AND 3)
);
GO

CREATE INDEX IX_AuditLog_Entity ON dbo.AuditLog (EntityName, EntityId, OccurredAt DESC);
CREATE INDEX IX_AuditLog_OccurredAt ON dbo.AuditLog (OccurredAt DESC);
GO


EXEC sp_addextendedproperty N'MS_Description', N'标签（库存最小管理单元）', N'SCHEMA', N'dbo', N'TABLE', N'Label';
EXEC sp_addextendedproperty N'MS_Description', N'库存余额（三数量口径，核心表）', N'SCHEMA', N'dbo', N'TABLE', N'InventoryBalance';
EXEC sp_addextendedproperty N'MS_Description', N'库存流水（只增不改，唯一真相）', N'SCHEMA', N'dbo', N'TABLE', N'InventoryTransaction';
EXEC sp_addextendedproperty N'MS_Description', N'库存分配/预留记录', N'SCHEMA', N'dbo', N'TABLE', N'InventoryAllocation';
EXEC sp_addextendedproperty N'MS_Description', N'库存日结快照', N'SCHEMA', N'dbo', N'TABLE', N'InventorySnapshot';
EXEC sp_addextendedproperty N'MS_Description', N'Outbox 事件发件箱', N'SCHEMA', N'dbo', N'TABLE', N'OutboxMessage';
EXEC sp_addextendedproperty N'MS_Description', N'审计日志', N'SCHEMA', N'dbo', N'TABLE', N'AuditLog';
GO

PRINT N'02-inventory.sql 执行完成：标签 + 库存域 7 张表';
GO
