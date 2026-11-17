using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData;

/// <summary>
/// 单位写用例。单位是"编码型主数据"（主键就是编码），
/// 所以没有 UpdateCode 这类方法 —— 编码不可变是设计，不是遗漏。
/// </summary>
public interface IUnitCommands
{
    /// <summary>新建单位。</summary>
    Task CreateAsync(CreateUnitRequest request, CancellationToken cancellationToken);

    /// <summary>修改名称与小数位。</summary>
    Task UpdateAsync(string unitCode, UpdateUnitRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用。</summary>
    Task SetActiveAsync(string unitCode, bool isActive, CancellationToken cancellationToken);
}

/// <summary>
/// 往来单位写用例。
/// </summary>
public interface IPartnerCommands
{
    /// <summary>新建往来单位，返回新 Id。</summary>
    Task<long> CreateAsync(CreatePartnerRequest request, CancellationToken cancellationToken);

    /// <summary>修改往来单位。</summary>
    Task UpdateAsync(long id, UpdatePartnerRequest request, CancellationToken cancellationToken);

    /// <summary>启用/停用。</summary>
    Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken);
}
