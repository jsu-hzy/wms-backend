using Wms.Domain.Common;

namespace Wms.Domain.MasterData;

/// <summary>
/// 物料主数据。
///
/// 三个开关（<see cref="IsBatchManaged"/> / <see cref="IsShelfLifeManaged"/> / <see cref="IsInspectionExempt"/>）
/// 决定下游行为：收货时是否填批次号、是否做效期预警、是否要先质检才能上架。
/// 把它们放在物料主数据上而不是收货单上，是因为这是物料属性，不是一次性决策。
///
/// 为什么创建走静态工厂、修改走方法，而不是 public setter？
/// 因为规则必须有一个绕不过去的入口。只要属性能被任意代码赋值，
/// "管效期必须管批次"这条规则就只能靠调用方自觉，早晚有人写出效期物料没批次号的数据。
/// </summary>
public sealed class Material : AuditedEntity
{
    /// <summary>物料编码（业务唯一）。数据库有 UQ_Material_Code 兜底。</summary>
    public string MaterialCode { get; private set; } = string.Empty;

    /// <summary>物料名称。</summary>
    public string MaterialName { get; private set; } = string.Empty;

    /// <summary>规格型号，如 直径 10mm×3000mm。</summary>
    public string? Specification { get; private set; }

    /// <summary>物料分类编码。一期不建分类表，先留字段给报表分组用。</summary>
    public string? CategoryCode { get; private set; }

    /// <summary>基本计量单位，外键指向 <see cref="Unit"/>。</summary>
    public string BaseUnitCode { get; private set; } = string.Empty;

    /// <summary>是否按批次管理。false 时收货批次号为空，FEFO 策略对该物料无效。</summary>
    public bool IsBatchManaged { get; private set; }

    /// <summary>是否按效期管理。true 才会做临期预警、拣货校验过期。</summary>
    public bool IsShelfLifeManaged { get; private set; }

    /// <summary>是否免检。true 时收货后直接进可用库存，不进待检区。</summary>
    public bool IsInspectionExempt { get; private set; }

    /// <summary>安全库存，用于预警报表。类型是 <see cref="Quantity"/> 而不是裸 decimal。</summary>
    public Quantity SafetyStock { get; private set; }

    /// <summary>是否启用。</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>备注。</summary>
    public string? Remark { get; private set; }

    /// <summary>导航属性：基本单位。</summary>
    public Unit? BaseUnit { get; private set; }

    /// <summary>导航属性：该物料的单位换算规则。</summary>
    public ICollection<UnitConversion> Conversions { get; private set; } = [];

    /// <summary>
    /// 新建物料。编码一旦确定不可再改 —— 编码是业务唯一标识，改了等于换了一个物料，
    /// 历史单据上的编码会对不上，库存也找不到归属。
    /// </summary>
    public static Material Create(
        string materialCode,
        string materialName,
        string baseUnitCode,
        bool isBatchManaged,
        bool isShelfLifeManaged,
        bool isInspectionExempt,
        Quantity safetyStock,
        string? specification = null,
        string? categoryCode = null,
        string? remark = null)
    {
        EnsureText(materialCode, "物料编码", 32);
        EnsureText(materialName, "物料名称", 100);
        EnsureText(baseUnitCode, "基本单位编码", 16);

        // 这条规则的价值在于：效期是挂在批次上的。不管批次就没有批次号，
        // 也就没有地方记生产日期和有效期，效期预警会变成永远查不到数据的空功能。
        if (isShelfLifeManaged && !isBatchManaged)
        {
            throw new DomainException(
                $"物料 {materialCode} 要求管效期但没开批次管理：效期必须挂在批次上，否则没有放效期的位置。");
        }

        return new Material
        {
            MaterialCode = materialCode.Trim(),
            MaterialName = materialName.Trim(),
            BaseUnitCode = baseUnitCode.Trim(),
            IsBatchManaged = isBatchManaged,
            IsShelfLifeManaged = isShelfLifeManaged,
            IsInspectionExempt = isInspectionExempt,
            SafetyStock = safetyStock,
            Specification = Normalize(specification),
            CategoryCode = Normalize(categoryCode),
            Remark = Normalize(remark),
            IsActive = true
        };
    }

    /// <summary>
    /// 修改可变的业务属性。
    ///
    /// 注意这里**没有**批次/效期两个开关的参数：它们不能在后期改。
    /// 因为库存已经按旧规则记录 —— 把一个原本不管批次的物料改成管批次，
    /// 那些已经存在的"无批次库存"立刻变成孤儿数据，永远对不上账。
    /// 真要改只能停用旧物料、新建一个，让历史数据保持自洽。
    /// </summary>
    public void Update(
        string materialName,
        string? specification,
        string? categoryCode,
        bool isInspectionExempt,
        Quantity safetyStock,
        string? remark)
    {
        EnsureText(materialName, "物料名称", 100);

        MaterialName = materialName.Trim();
        Specification = Normalize(specification);
        CategoryCode = Normalize(categoryCode);
        IsInspectionExempt = isInspectionExempt;
        SafetyStock = safetyStock;
        Remark = Normalize(remark);
    }

    /// <summary>
    /// 停用。主数据一律不做物理删除：历史单据、库存流水都要能显示这个物料的名字，
    /// 删掉之后报表里就只剩一串孤立的 Id。
    /// </summary>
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
            throw new DomainException($"{fieldName}长度不能超过 {maxLength} 个字符，当前 {value.Trim().Length}。");
        }
    }

    /// <summary>空字符串统一存成 null，避免"空字符串"和"没填"在数据库里变成两种形态。</summary>
    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
