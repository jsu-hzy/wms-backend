using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 仓库。
///
/// <see cref="IsVirtual"/> 是这张表里唯一需要解释的字段：
/// true 表示"在途虚拟仓"—— 货已发出、接收方还没确认时，库存挂在这里。
/// 它不是物理位置，不参与货位管理。
///
/// 为什么"在途"要用一个虚拟仓，而不直接扣掉库存？
/// 因为货确实还在公司资产里，只是不在任何一个实体货架上。
/// 直接扣掉会让"账实不符"，而挂到在途仓则能回答"货在哪"。
/// 报表统计必须能排除它，否则会虚增在库量。
/// </summary>
public sealed class Warehouse : AuditedEntity
{
    /// <summary>仓库编码，如 WH01。数据库唯一。</summary>
    public string WarehouseCode { get; private set; } = string.Empty;

    /// <summary>仓库名称。</summary>
    public string WarehouseName { get; private set; } = string.Empty;

    /// <summary>是否在途虚拟仓。</summary>
    public bool IsVirtual { get; private set; }

    /// <summary>是否启用。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>导航属性：仓库下的库区。</summary>
    public ICollection<Zone> Zones { get; private set; } = [];

    /// <summary>
    /// 新建仓库。<see cref="IsVirtual"/> 只在创建时确定：
    /// 一个真实仓库不可能"变成"在途虚拟仓，反之亦然 ——
    /// 那会让历史库存的去向彻底说不清。
    /// </summary>
    public static Warehouse Create(string warehouseCode, string warehouseName, bool isVirtual)
    {
        EnsureText(warehouseCode, "仓库编码", 16);
        EnsureText(warehouseName, "仓库名称", 64);

        return new Warehouse
        {
            WarehouseCode = warehouseCode.Trim(),
            WarehouseName = warehouseName.Trim(),
            IsVirtual = isVirtual,
            IsActive = true
        };
    }

    /// <summary>修改名称。编码与虚拟仓标记不可改。</summary>
    public void Update(string warehouseName)
    {
        EnsureText(warehouseName, "仓库名称", 64);
        WarehouseName = warehouseName.Trim();
    }

    /// <summary>停用。仓库下有库区时不应该停用，这条约束在应用层校验。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>重新启用。</summary>
    public void Activate() => IsActive = true;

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
