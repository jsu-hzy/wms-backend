/* ==================================================================
   07-报表视图（M7）
   ------------------------------------------------------------------
   为什么报表必须走视图，而不是直接 join 业务表？
   业务表改一个字段名，30 个报表 SQL 会一起崩，而且是运行期崩。
   视图是业务表与报表之间的防腐层：表的形状变了，只改视图，报表不动。

   执行方式：本脚本是 DDL，不随应用启动执行，也不在任何自动迁移里。
   手工执行前请确认当前库确实是目标库（生产环境务必先备份）。
   ================================================================== */

:setvar DbName "WmsDb"
USE [$(DbName)];
GO

SET NOCOUNT ON;
GO

/* ------------------------------------------------------------------
   1. 库存现存量：物料 × 仓库 × 库存状态
   ------------------------------------------------------------------
   为什么不带库位/批次维度？
   报表的第一屏要看的是"某个物料还有多少"，库位与批次属于下钻细节。
   维度越细，GROUP BY 越慢，而使用者真正关心的是汇总。
   可用量在这里算好，避免每个报表各写一遍 (OnHand - Allocated - Frozen) 再各写错一次。
------------------------------------------------------------------ */
CREATE OR ALTER VIEW dbo.vw_InventoryOnHand
AS
SELECT
    b.MaterialId,
    b.WarehouseId,
    b.Status,
    SUM(b.OnHand)                                   AS OnHand,
    SUM(b.Allocated)                                AS Allocated,
    SUM(b.Frozen)                                   AS Frozen,
    SUM(b.OnHand - b.Allocated - b.Frozen)          AS Available,
    COUNT(DISTINCT b.LocationId)                    AS LocationCount,
    COUNT(DISTINCT b.LabelId)                       AS LabelCount
FROM dbo.InventoryBalance AS b
GROUP BY b.MaterialId, b.WarehouseId, b.Status;
GO

/* ------------------------------------------------------------------
   2. 库存流水日报：按日 × 物料 × 变动类型
   ------------------------------------------------------------------
   为什么按日聚合而不是按笔？
   财务与计划看的是"今天进了多少、出了多少、盘亏多少"；
   逐笔明细在排查时用 InventoryTransaction 直接查，不必做成报表。
   按日聚合还能天然吃到 (OccurredAt, Id) 的聚集索引。
------------------------------------------------------------------ */
CREATE OR ALTER VIEW dbo.vw_InventoryTransactionDaily
AS
SELECT
    CAST(t.OccurredAt AS date)      AS OccurDate,
    t.MaterialId,
    t.WarehouseId,
    t.MoveType,
    SUM(t.QuantityDelta)            AS QuantityDelta,
    COUNT(*)                        AS TransactionCount
FROM dbo.InventoryTransaction AS t
GROUP BY CAST(t.OccurredAt AS date), t.MaterialId, t.WarehouseId, t.MoveType;
GO

/* ------------------------------------------------------------------
   3. 拣货任务进度：按库区 × 状态
   ------------------------------------------------------------------
   为什么按库区聚合？
   库区是作业分派与数据权限的最小单位，班长关心的就是"我这个区还有多少活"。
   完成率在这里算，避免前端各算一遍（四舍五入的写法还常常不一致）。
------------------------------------------------------------------ */
CREATE OR ALTER VIEW dbo.vw_PickTaskProgress
AS
SELECT
    p.ZoneId,
    p.Status,
    COUNT(*)                                                AS TaskCount,
    SUM(p.RequiredQuantity)                                 AS RequiredQuantity,
    SUM(p.PickedQuantity)                                   AS PickedQuantity,
    CAST(
        CASE WHEN SUM(p.RequiredQuantity) = 0 THEN 0
             ELSE SUM(p.PickedQuantity) / SUM(p.RequiredQuantity)
        END AS decimal(9,4))                                AS CompletionRate
FROM dbo.PickTask AS p
GROUP BY p.ZoneId, p.Status;
GO
