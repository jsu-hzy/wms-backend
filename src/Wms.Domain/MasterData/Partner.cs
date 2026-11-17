using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 往来单位（供应商 + 客户）。
///
/// 合并成一张表的原因见 <see cref="PartnerType"/> 的注释。
/// 注意单据上仍然要按类型过滤：收货单只能选供应商，发货单只能选客户 ——
/// 合并表不等于放弃语义校验，校验点在单据保存时做。
/// </summary>
public sealed class Partner : AuditedEntity
{
    /// <summary>往来单位编码。数据库唯一。</summary>
    public string PartnerCode { get; private set; } = string.Empty;

    /// <summary>名称。</summary>
    public string PartnerName { get; private set; } = string.Empty;

    /// <summary>角色：供应商 / 客户 / 两者。</summary>
    public PartnerType PartnerType { get; private set; }

    /// <summary>联系人。</summary>
    public string? ContactPerson { get; private set; }

    /// <summary>联系电话。</summary>
    public string? ContactPhone { get; private set; }

    /// <summary>地址。</summary>
    public string? Address { get; private set; }

    /// <summary>是否启用。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// 新建往来单位。编码不可改（同物料、单位的理由：单据靠它引用）。
    /// </summary>
    public static Partner Create(
        string partnerCode,
        string partnerName,
        PartnerType partnerType,
        string? contactPerson = null,
        string? contactPhone = null,
        string? address = null)
    {
        EnsureCode(partnerCode);
        EnsureName(partnerName);
        EnsureType(partnerType);

        return new Partner
        {
            PartnerCode = partnerCode.Trim(),
            PartnerName = partnerName.Trim(),
            PartnerType = partnerType,
            ContactPerson = Normalize(contactPerson),
            ContactPhone = Normalize(contactPhone),
            Address = Normalize(address),
            IsActive = true
        };
    }

    /// <summary>修改名称、角色与联系方式。</summary>
    public void Update(
        string partnerName,
        PartnerType partnerType,
        string? contactPerson,
        string? contactPhone,
        string? address)
    {
        EnsureName(partnerName);
        EnsureType(partnerType);

        PartnerName = partnerName.Trim();
        PartnerType = partnerType;
        ContactPerson = Normalize(contactPerson);
        ContactPhone = Normalize(contactPhone);
        Address = Normalize(address);
    }

    /// <summary>停用。历史收货单/发货单还要显示这家单位的名字。</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>重新启用。</summary>
    public void Activate() => IsActive = true;

    private static void EnsureCode(string partnerCode)
    {
        if (string.IsNullOrWhiteSpace(partnerCode))
        {
            throw new DomainException("往来单位编码不能为空。");
        }

        if (partnerCode.Trim().Length > 32)
        {
            throw new DomainException($"往来单位编码不能超过 32 个字符，当前 {partnerCode.Trim().Length}。");
        }
    }

    private static void EnsureName(string partnerName)
    {
        if (string.IsNullOrWhiteSpace(partnerName))
        {
            throw new DomainException("往来单位名称不能为空。");
        }

        if (partnerName.Trim().Length > 100)
        {
            throw new DomainException($"往来单位名称不能超过 100 个字符，当前 {partnerName.Trim().Length}。");
        }
    }

    /// <summary>
    /// 校验角色必须是已定义的值。
    /// 关键点：<c>Enum.IsDefined</c> 能拦住强转出来的 (PartnerType)0 或 (PartnerType)9 ——
    /// 传入的 JSON 里写 partnerType: 0 时，C# 不会报错，只会静默得到一个非法枚举值。
    /// </summary>
    private static void EnsureType(PartnerType partnerType)
    {
        if (!Enum.IsDefined(partnerType))
        {
            throw new DomainException(
                $"往来单位类型 {(byte)partnerType} 不是合法值，只允许 1(供应商) / 2(客户) / 3(两者)。");
        }
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
