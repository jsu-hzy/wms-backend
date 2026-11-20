namespace Wms.Domain.Stocktake;

/// <summary>盘点计划状态：1 新建 2 进行中 3 已完成 4 已取消（对应 CK_StocktakePlan_Status）。</summary>
public enum StocktakePlanStatus : byte
{
    /// <summary>新建：只生成了快照，还没开始盘。</summary>
    Created = 1,

    /// <summary>进行中：已开始录实盘数。</summary>
    InProgress = 2,

    /// <summary>已完成：差异已过账。</summary>
    Completed = 3,

    /// <summary>已取消。</summary>
    Cancelled = 4
}

/// <summary>盘点任务状态：1 待盘点 2 盘点中 3 已完成（对应 CK_StocktakeTask_Status）。</summary>
public enum StocktakeTaskStatus : byte
{
    /// <summary>待盘点。</summary>
    WaitCount = 1,

    /// <summary>盘点中。</summary>
    Counting = 2,

    /// <summary>已完成。</summary>
    Completed = 3
}

/// <summary>盘点行状态：1 待盘 2 已盘 3 待复盘 4 已确认 5 已过账（对应 CK_StocktakeLine_Status）。</summary>
public enum StocktakeLineStatus : byte
{
    /// <summary>待盘。</summary>
    WaitCount = 1,

    /// <summary>已盘。</summary>
    Counted = 2,

    /// <summary>待复盘：差异较大需要第二人复核。</summary>
    WaitRecheck = 3,

    /// <summary>已确认。</summary>
    Confirmed = 4,

    /// <summary>已过账：库存已按实盘数调整。</summary>
    Posted = 5
}

/// <summary>盘点方式：1 静态（冻结库区） 2 动态（边作业边盘）。</summary>
public enum StocktakeMode : byte
{
    /// <summary>静态盘点：冻结库区，期间不允许出入库。盘点最准，但影响作业。</summary>
    Static = 1,

    /// <summary>动态盘点：不冻结，靠快照与实盘对比。作业不停，但盘点期间有变动。</summary>
    Dynamic = 2
}
