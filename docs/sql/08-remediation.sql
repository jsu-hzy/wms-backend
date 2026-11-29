/* ============================================================================
   08-remediation.sql —— 改造期结构变更（B1）
   ----------------------------------------------------------------------------
   配套文档：docs/09-业务流程改造方案与验收标准.md §4
   特性：可重复执行。每处变更都先判断存在性，重复跑不会报错、不会重复回填。
   执行方式（对目标库分别执行）：
     sqlcmd -S . -E -d WmsDb_Test -b -i docs\sql\08-remediation.sql
     sqlcmd -S . -E -d WmsDb      -b -i docs\sql\08-remediation.sql

   本次包含：
     D2  ReceiptOrderLine 增加 QualifiedQuantity / UnqualifiedQuantity
     D3  放宽 CK_ReceiptOrderLine_Status 到 1..8（新增部分合格、全拒收两个状态）
     D4  PickTask 增加 RequisitionOrderLineNo（B3 按行扣减用，先建列不接代码）

   不包含（按文档顺延）：
     D1  Warehouse.DefaultReceivingLocationId —— 与 S-A2 收货暂存位改造同批（B3）
     D5  Zone.IsCounting —— 与 S-D1 静态盘点冻结同批（B3）
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

/* ── D2. 收货行：合格 / 不合格数量 ───────────────────────────────────────────
   为什么必须落列，而不是每次从 InspectionOrder 汇总？
   上架、单据完成判断、拒收单生成都要读这两个数，属于高频路径；
   汇总子表会让"一行上架"变成一次多表聚合，且在质检多次（抽检）时口径容易漂。
   列上的值是"该行质检结论的汇总"，明细仍在 InspectionOrder 里，两者由领域方法同时写。
   -------------------------------------------------------------------------- */
IF COL_LENGTH('dbo.ReceiptOrderLine', 'QualifiedQuantity') IS NULL
BEGIN
    ALTER TABLE dbo.ReceiptOrderLine
        ADD QualifiedQuantity decimal(18,4) NOT NULL
            CONSTRAINT DF_ReceiptOrderLine_Qualified DEFAULT(0);
END
GO

IF COL_LENGTH('dbo.ReceiptOrderLine', 'UnqualifiedQuantity') IS NULL
BEGIN
    ALTER TABLE dbo.ReceiptOrderLine
        ADD UnqualifiedQuantity decimal(18,4) NOT NULL
            CONSTRAINT DF_ReceiptOrderLine_Unqualified DEFAULT(0);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = 'CK_ReceiptOrderLine_Qualified'
      AND parent_object_id = OBJECT_ID('dbo.ReceiptOrderLine'))
BEGIN
    ALTER TABLE dbo.ReceiptOrderLine
        ADD CONSTRAINT CK_ReceiptOrderLine_Qualified
            CHECK (QualifiedQuantity >= 0 AND UnqualifiedQuantity >= 0);
END
GO

/* 历史数据回填：老版本把"整行合格/不合格"记在 Status 上，数量没有拆。
   回填口径 = 实收 − 拒收（老版本质检校验保证了这个数就是待检量）。
   只回填三个终态，且只回填一次（条件里带 = 0），重复执行不会覆盖后续真实数据。 */
UPDATE dbo.ReceiptOrderLine
SET QualifiedQuantity =
        CASE WHEN Status IN (4, 6) AND ReceivedQuantity > RejectedQuantity
             THEN ReceivedQuantity - RejectedQuantity ELSE 0 END,
    UnqualifiedQuantity =
        CASE WHEN Status = 5 AND ReceivedQuantity > RejectedQuantity
             THEN ReceivedQuantity - RejectedQuantity ELSE 0 END
WHERE Status IN (4, 5, 6)
  AND QualifiedQuantity = 0
  AND UnqualifiedQuantity = 0;
GO

/* ── D3. 放宽行状态约束到 1..8 ──────────────────────────────────────────────
   1 待收 2 已收 3 质检中 4 合格 5 不合格 6 已上架 7 部分合格 8 全拒收
   为什么新增 7/8 而不是复用 5：
   "部分合格"和"全不合格"在业务上完全不同——前者还有货要上架，后者只能退运。
   复用一个值，上架环节就必须再查数量才能判断，规则会从状态机漏回用例层。
   -------------------------------------------------------------------------- */
IF EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = 'CK_ReceiptOrderLine_Status'
      AND parent_object_id = OBJECT_ID('dbo.ReceiptOrderLine'))
BEGIN
    ALTER TABLE dbo.ReceiptOrderLine DROP CONSTRAINT CK_ReceiptOrderLine_Status;
END
GO

ALTER TABLE dbo.ReceiptOrderLine
    ADD CONSTRAINT CK_ReceiptOrderLine_Status CHECK (Status BETWEEN 1 AND 8);
GO

/* ── D8. 修正"超收上限"的口径 ──────────────────────────────────────────────
   旧约束：(Received + Rejected) <= Expected × 1.5
   新约束： Received <= Expected × 1.5
   为什么必须改：Received 是到货清点总数，Rejected 是其中当场不收的那部分，
   两者相加等于把拒收算了两遍。按旧规则，"应收 10、到货 10、全部拒收"
   （10 + 10 = 20 > 15）会被判成超收，可它恰恰是最常见的整批退货场景；
   被拒之后这一行既进不了质检也上不了架，单据永远完不成。
   -------------------------------------------------------------------------- */
IF EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = 'CK_ReceiptOrderLine_NotExceed'
      AND parent_object_id = OBJECT_ID('dbo.ReceiptOrderLine'))
BEGIN
    ALTER TABLE dbo.ReceiptOrderLine DROP CONSTRAINT CK_ReceiptOrderLine_NotExceed;
END
GO

ALTER TABLE dbo.ReceiptOrderLine
    ADD CONSTRAINT CK_ReceiptOrderLine_NotExceed
        CHECK (ReceivedQuantity <= ExpectedQuantity * 1.5);
GO

/* ── D4. 拣货任务：来源要料行号 ─────────────────────────────────────────────
   为什么冗余行号，而不是靠 RequisitionOrderLineId 反查？
   扣库存必须按 (单号, 行号) 精确匹配占用（R01）。任务已经带了行 Id，
   但每次扣减都回查出库域的行号会把两个域的耦合做进热路径；
   生成任务时把行号一起写下来，扣减时直接用。
   -------------------------------------------------------------------------- */
IF COL_LENGTH('dbo.PickTask', 'RequisitionOrderLineNo') IS NULL
BEGIN
    ALTER TABLE dbo.PickTask
        ADD RequisitionOrderLineNo int NULL;
END
GO

PRINT N'08-remediation.sql 执行完成：D2/D3/D4 已就绪。';
GO

/* ── D5. 库区盘点冻结标记 ───────────────────────────────────────────────────
   盘点期间禁止该库区收发货：标记放在库区上，库存域写入前读它判断。
   -------------------------------------------------------------------------- */
IF COL_LENGTH('dbo.Zone', 'IsCounting') IS NULL
BEGIN
    ALTER TABLE dbo.Zone
        ADD IsCounting bit NOT NULL CONSTRAINT DF_Zone_IsCounting DEFAULT(0);
END
GO

/* ── D8. 写动作幂等键 ───────────────────────────────────────────────────────
   键 = (Action, SourceNo, SourceLineNo)。同键重复请求直接返回上次结果，
   不重复扣减也不重复生成单据。结果 JSON 留在这里，调用方不必反查多张表。
   -------------------------------------------------------------------------- */
IF OBJECT_ID('dbo.WriteIdempotency', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.WriteIdempotency
    (
        Id            bigint IDENTITY(1,1) NOT NULL,
        Action        nvarchar(64)  NOT NULL,
        SourceNo      nvarchar(64)  NOT NULL,
        SourceLineNo  int           NULL,
        ResultJson    nvarchar(max) NULL,
        CreatedAt     datetime2(3)  NOT NULL CONSTRAINT DF_WriteIdempotency_CreatedAt DEFAULT(SYSDATETIME()),
        CONSTRAINT PK_WriteIdempotency PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT UQ_WriteIdempotency_Key UNIQUE (Action, SourceNo, SourceLineNo)
    );
END
GO

/* ============================================================================
   回滚（仅在需要整体退回时手工执行，不要和上面的脚本一起跑）
   ----------------------------------------------------------------------------
   ALTER TABLE dbo.PickTask DROP COLUMN RequisitionOrderLineNo;
   ALTER TABLE dbo.ReceiptOrderLine DROP CONSTRAINT CK_ReceiptOrderLine_Status;
   ALTER TABLE dbo.ReceiptOrderLine ADD CONSTRAINT CK_ReceiptOrderLine_Status CHECK (Status BETWEEN 1 AND 6);
   ALTER TABLE dbo.ReceiptOrderLine DROP CONSTRAINT CK_ReceiptOrderLine_Qualified;
   ALTER TABLE dbo.ReceiptOrderLine DROP COLUMN UnqualifiedQuantity;
   ALTER TABLE dbo.ReceiptOrderLine DROP COLUMN QualifiedQuantity;
   ============================================================================ */
