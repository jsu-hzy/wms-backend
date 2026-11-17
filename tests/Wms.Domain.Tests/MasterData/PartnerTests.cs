using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Domain.Tests.MasterData;

/// <summary>
/// 往来单位的业务规则测试。
///
/// 最值得测的是"非法枚举值"：接口层传的是 byte，`(PartnerType)0` 在 C# 里完全合法，
/// 编译器不会拦，只有在领域层用 Enum.IsDefined 才能把它挡在数据库之外。
/// 一旦漏掉，报表按类型分组时这条记录会凭空消失。
/// </summary>
public sealed class PartnerTests
{
    [Fact]
    public void 新建供应商成功()
    {
        var partner = Partner.Create("SUP-100", "测试供应商", PartnerType.Supplier, "张三", "13800000000");

        Assert.True(partner.IsActive);
        Assert.Equal(PartnerType.Supplier, partner.PartnerType);
        Assert.Equal("张三", partner.ContactPerson);
    }

    [Fact]
    public void 非法类型值应被拒绝()
    {
        Assert.Throws<DomainException>(() =>
            Partner.Create("SUP-101", "测试供应商", (PartnerType)0));
    }

    [Fact]
    public void 名称为空应被拒绝()
    {
        Assert.Throws<DomainException>(() =>
            Partner.Create("SUP-102", "   ", PartnerType.Supplier));
    }

    [Fact]
    public void 修改角色后应生效()
    {
        var partner = Partner.Create("SUP-103", "测试单位", PartnerType.Supplier);

        partner.Update("测试单位", PartnerType.Both, null, null, null);

        Assert.Equal(PartnerType.Both, partner.PartnerType);
    }

    [Fact]
    public void 联系方式的空白应归一为null()
    {
        var partner = Partner.Create("SUP-104", "测试单位", PartnerType.Customer, "  ", "", "   ");

        Assert.Null(partner.ContactPerson);
        Assert.Null(partner.ContactPhone);
        Assert.Null(partner.Address);
    }

    [Fact]
    public void 停用后仍是同一条记录()
    {
        var partner = Partner.Create("SUP-105", "测试单位", PartnerType.Supplier);

        partner.Deactivate();

        Assert.False(partner.IsActive);
        Assert.Equal("SUP-105", partner.PartnerCode);
    }
}
