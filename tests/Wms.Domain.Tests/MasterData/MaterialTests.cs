using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Domain.Tests.MasterData;

/// <summary>
/// 物料主数据的业务规则测试。
///
/// 这一组测试守着三条最容易在真实项目里出事的规则：
/// 效期必须挂批次、编码不可改、停用代替删除。
/// 它们都是"悄悄写坏数据"的类型 —— 不报错，但要到盘点对不上账时才暴露。
/// </summary>
public sealed class MaterialTests
{
    private static Material NewMaterial(
        bool isBatchManaged = true,
        bool isShelfLifeManaged = false) => Material.Create(
        materialCode: "MAT-100",
        materialName: "测试物料",
        baseUnitCode: "KG",
        isBatchManaged: isBatchManaged,
        isShelfLifeManaged: isShelfLifeManaged,
        isInspectionExempt: false,
        safetyStock: Quantity.Of(10m));

    [Fact]
    public void 新建物料默认启用()
    {
        var material = NewMaterial();

        Assert.True(material.IsActive);
        Assert.Equal("MAT-100", material.MaterialCode);
        Assert.Equal(10m, material.SafetyStock.Value);
    }

    [Fact]
    public void 管效期但不管批次应被拒绝()
    {
        var exception = Assert.Throws<DomainException>(() =>
            NewMaterial(isBatchManaged: false, isShelfLifeManaged: true));

        // 断言提示里点明了原因，而不是只说"参数非法"——
        // 现场人员看到这句话才知道该去改哪个开关
        Assert.Contains("批次", exception.Message);
    }

    [Fact]
    public void 编码为空应被拒绝()
    {
        Assert.Throws<DomainException>(() => Material.Create(
            materialCode: "   ",
            materialName: "测试物料",
            baseUnitCode: "KG",
            isBatchManaged: false,
            isShelfLifeManaged: false,
            isInspectionExempt: true,
            safetyStock: Quantity.Zero));
    }

    [Fact]
    public void 修改时名称为空应被拒绝且原值不变()
    {
        var material = NewMaterial();

        Assert.Throws<DomainException>(() =>
            material.Update("  ", null, null, true, Quantity.Zero, null));

        // 失败不能留下半个状态：名称还是原来的
        Assert.Equal("测试物料", material.MaterialName);
    }

    [Fact]
    public void 停用后可以重新启用()
    {
        var material = NewMaterial();

        material.Deactivate();
        Assert.False(material.IsActive);

        material.Activate();
        Assert.True(material.IsActive);
    }

    [Fact]
    public void 修改时空白规格应归一为null()
    {
        var material = NewMaterial();

        material.Update("测试物料（改）", "   ", "", true, Quantity.Of(20m), "  ");

        Assert.Null(material.Specification);
        Assert.Null(material.CategoryCode);
        Assert.Null(material.Remark);
        Assert.Equal(20m, material.SafetyStock.Value);
    }
}
