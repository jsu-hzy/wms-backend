namespace Wms.Domain.Identity;

/// <summary>
/// 权限点类型。
///
/// 为什么要区分菜单 / 操作 / 接口？
/// 因为三者的校验位置不同：菜单只影响前端显隐，操作点影响按钮是否可点，
/// 接口必须由后端校验。混在一起会导致"以为给了权限、其实后端没拦"。
/// 前端只做体验，后端必须二次校验 —— 改个前端就能越权是常见事故。
/// </summary>
public enum PermissionType : byte
{
    /// <summary>菜单：控制左侧导航是否出现。</summary>
    Menu = 1,

    /// <summary>操作点：控制按钮是否可用（如"提交拣货"）。</summary>
    Action = 2,

    /// <summary>接口：后端必须校验的那一类，真正决定能不能调用。</summary>
    Api = 3
}
