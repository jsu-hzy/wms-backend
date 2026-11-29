using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 库区。仓库下面的一层，比如"原料库区""成品拣货区"。
///
/// 为什么库区是独立一层，而不是货位上的一个标签？
/// 因为库区是**作业分派与数据权限的最小单位**：
/// 任务单按物料所在库区派给对应的人员，PDA 也只让员工看到自己绑定库区的任务。
/// 如果只有货位没有库区，"这个人能干什么活"就没有落脚点。
/// </summary>
public sealed class Zone : AuditedEntity
{
    /// <summary>库区编码，如 Z-RCV。数据库唯一。</summary>
    public string ZoneCode { get; private set; } = string.Empty;

    /// <summary>库区名称。</summary>
    public string ZoneName { get; private set; } = string.Empty;

    /// <summary>所属仓库。</summary>
    public long WarehouseId { get; private set; }

    /// <summary>库区类型，决定这个库区的货能不能被分配。</summary>
    public ZoneType ZoneType { get; private set; } = ZoneType.Storage;

    /// <summary>是否启用。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>是否正在盘点：盘点期间禁止收货与发货。</summary>
    public bool IsCounting { get; private set; }

    /// <summary>导航属性：所属仓库。</summary>
    public Warehouse? Warehouse { get; private set; }

    /// <summary>导航属性：库区下的货位。</summary>
    public ICollection<Location> Locations { get; private set; } = [];

    /// <summary>导航属性：可作业本库区的人员绑定。</summary>
    public ICollection<EmployeeZone> EmployeeBindings { get; private set; } = [];

    /// <summary>
    /// 新建库区。
    ///
    /// 为什么 ZoneType 要用 Enum.IsDefined 校验？
    /// 接口层收到的是数字，若前端传了 7，C# 强转不会报错，
    /// 于是数据库里出现一个"既不是收货区也不是存储区"的库区 ——
    /// 上架推荐、拣货派工都会因为match不到类型而静默跳过它。
    /// </summary>
    public static Zone Create(string zoneCode, string zoneName, long warehouseId, ZoneType zoneType)
    {
        EnsureText(zoneCode, "库区编码", 16);
        EnsureText(zoneName, "库区名称", 64);

        if (warehouseId <= 0)
        {
            throw new DomainException("库区必须归属某个仓库。");
        }

        if (!Enum.IsDefined(zoneType))
        {
            throw new DomainException($"库区类型 {(byte)zoneType} 不是合法值，只允许 1~6。");
        }

        return new Zone
        {
            ZoneCode = zoneCode.Trim(),
            ZoneName = zoneName.Trim(),
            WarehouseId = warehouseId,
            ZoneType = zoneType,
            IsActive = true
        };
    }

    /// <summary>修改名称与类型。所属仓库不可改（改了等于换库区，库存归属会乱）。</summary>
    public void Update(string zoneName, ZoneType zoneType)
    {
        EnsureText(zoneName, "库区名称", 64);

        if (!Enum.IsDefined(zoneType))
        {
            throw new DomainException($"库区类型 {(byte)zoneType} 不是合法值，只允许 1~6。");
        }

        ZoneName = zoneName.Trim();
        ZoneType = zoneType;
    }

    /// <summary>停用。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>重新启用。</summary>
    public void Activate() => IsActive = true;

    /// <summary>开始盘点：锁住该库区的出入库。</summary>
    public void StartCounting() => IsCounting = true;

    /// <summary>结束盘点：解除出入库锁。</summary>
    public void FinishCounting() => IsCounting = false;

    private static void EnsureText(string value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{fieldName}不能为空。");
        }

        if (value.Trim().Length > maxLength)
        {
            throw new DomainException($"{fieldName}不能超过 {maxLength} 个字符，当前 {value.Trim().Length}。");
        }
    }
}
