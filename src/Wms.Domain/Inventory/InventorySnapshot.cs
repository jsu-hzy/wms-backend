using Wms.Domain.Common;

namespace Wms.Domain.Inventory;

/// <summary>
/// 库存日结快照：把某天某物料在某仓的账面数固化下来，供报表看走势。
/// 盘点开始时也会写一份，作为"盘点开始那一刻"的基准。
/// </summary>
public sealed class InventorySnapshot
{
    public long Id { get; private set; }

    public DateOnly SnapshotDate { get; private set; }

    public long MaterialId { get; private set; }

    public long WarehouseId { get; private set; }

    public decimal OnHand { get; private set; }

    public decimal Allocated { get; private set; }

    public decimal Frozen { get; private set; }

    public DateTime CreatedAt { get; private set; }

    private InventorySnapshot()
    {
    }

    public static InventorySnapshot Create(
        DateOnly snapshotDate,
        long materialId,
        long warehouseId,
        decimal onHand,
        decimal allocated,
        decimal frozen,
        DateTime createdAt)
    {
        if (materialId <= 0 || warehouseId <= 0)
        {
            throw new DomainException("库存快照必须指定物料与仓库。");
        }

        return new InventorySnapshot
        {
            SnapshotDate = snapshotDate,
            MaterialId = materialId,
            WarehouseId = warehouseId,
            OnHand = onHand,
            Allocated = allocated,
            Frozen = frozen,
            CreatedAt = createdAt
        };
    }
}
