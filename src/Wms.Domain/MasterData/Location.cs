using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 货位。库存真正的落点，编码形如 A-01-02-03（区-排-列-层）。
///
/// <see cref="PickSequence"/> 用来排拣货路径：
/// 数值小的先拣，避免操作员在仓库里来回折返。这是"少走路"这个朴素需求的数据化。
///
/// <see cref="MaxCapacity"/> 用于上架时推荐货位（超容量的不推荐），
/// 单位与物料基本单位一致。注意它是"建议上限"而不是硬约束 ——
/// 现场经常因为货位不够而临时超放，硬拦住反而没法作业。
/// </summary>
public sealed class Location : AuditedEntity
{
    /// <summary>货位编码。数据库唯一。</summary>
    public string LocationCode { get; private set; } = string.Empty;

    /// <summary>所属库区。</summary>
    public long ZoneId { get; private set; }

    /// <summary>巷道。</summary>
    public string? AisleCode { get; private set; }

    /// <summary>货架。</summary>
    public string? RackNo { get; private set; }

    /// <summary>层。</summary>
    public byte? LevelNo { get; private set; }

    /// <summary>位。</summary>
    public string? PositionNo { get; private set; }

    /// <summary>容量上限（与物料基本单位一致）。0 表示不限。</summary>
    public Quantity MaxCapacity { get; private set; }

    /// <summary>是否允许混放不同物料/批次。false 的货位称为"专位"。</summary>
    public bool IsMixAllowed { get; private set; } = true;

    /// <summary>拣货顺序，小的先拣。</summary>
    public int PickSequence { get; private set; }

    /// <summary>是否启用。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>导航属性：所属库区。</summary>
    public Zone? Zone { get; private set; }

    /// <summary>
    /// 新建货位。
    ///
    /// 为什么编码与所属库区在创建后不可改？
    /// 货位是库存的物理落点 —— 库存记录引用的是 LocationId。
    /// 允许改库区，等于让一批货"昨天在 A 区、今天在 B 区"，盘点时就无法解释货是怎么走过去的。
    /// 要调整就新建货位、把货移过去，让移动留下痕迹。
    /// </summary>
    public static Location Create(
        string locationCode,
        long zoneId,
        Quantity maxCapacity,
        bool isMixAllowed = true,
        int pickSequence = 0,
        string? aisleCode = null,
        string? rackNo = null,
        byte? levelNo = null,
        string? positionNo = null)
    {
        if (string.IsNullOrWhiteSpace(locationCode))
        {
            throw new DomainException("货位编码不能为空。");
        }

        if (locationCode.Trim().Length > 32)
        {
            throw new DomainException($"货位编码不能超过 32 个字符，当前 {locationCode.Trim().Length}。");
        }

        if (zoneId <= 0)
        {
            throw new DomainException("货位必须归属某个库区。");
        }

        if (pickSequence < 0)
        {
            throw new DomainException($"拣货顺序不能为负数，当前 {pickSequence}。");
        }

        return new Location
        {
            LocationCode = locationCode.Trim(),
            ZoneId = zoneId,
            MaxCapacity = maxCapacity,
            IsMixAllowed = isMixAllowed,
            PickSequence = pickSequence,
            AisleCode = Normalize(aisleCode),
            RackNo = Normalize(rackNo),
            LevelNo = levelNo,
            PositionNo = Normalize(positionNo),
            IsActive = true
        };
    }

    /// <summary>修改容量、混放策略与拣货顺序（货位编码与所属库区不可改）。</summary>
    public void Update(Quantity maxCapacity, bool isMixAllowed, int pickSequence)
    {
        if (pickSequence < 0)
        {
            throw new DomainException($"拣货顺序不能为负数，当前 {pickSequence}。");
        }

        MaxCapacity = maxCapacity;
        IsMixAllowed = isMixAllowed;
        PickSequence = pickSequence;
    }

    /// <summary>停用。已有库存的货位停用前应先移库，这条在应用层校验。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>重新启用。</summary>
    public void Activate() => IsActive = true;

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
