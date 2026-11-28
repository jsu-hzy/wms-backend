using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wms.Infrastructure.Persistence.Transactions;

/// <summary>
/// 请求级事务协调器：让同一数据库上的多个 <see cref="DbContext"/> 共用一个事务。
///
/// 为什么非要有它？
/// 本项目按域拆了 5 个 DbContext。拆开的好处是"编译期拿不到别人的表"，
/// 代价是"入库单状态"和"库存余额"天然落在两个上下文、两个事务里。
/// 于是出现了一类最难查的故障：库存已经提交、单据保存失败 ——
/// 账动了、单没动，重试还会被唯一约束挡住，只能人工改库。
///
/// 为什么不直接在用例里 new 一个 TransactionScope？
/// 那需要 DTC（分布式事务协调器），同库场景会被提升为分布式事务，
/// 运维成本、故障恢复复杂度都远超收益。本项目两库同实例，
/// 共享连接 + 共享事务就够了。
///
/// 使用方式（用例层）：
/// <code>
/// await using var scope = await _transactions.BeginAsync(_db, ct);
/// await _stockWriter.ReceiveInAsync(...);   // Writer 内部检测到活动事务后自动加入
/// order.MarkReceived();
/// await _db.SaveChangesAsync(ct);
/// await scope.CommitAsync(ct);
/// </code>
/// 不提交就离开 using，会自动回滚 —— "忘了提交"不会变成静默的脏数据。
/// </summary>
internal interface ITransactionCoordinator
{
    /// <summary>当前请求是否已经开启事务（Writer 靠它决定"加入"还是"自建"）。</summary>
    bool HasActiveTransaction { get; }

    /// <summary>开启事务。primary 是事务发起方，后续参与者通过 <see cref="EnlistAsync"/> 加入。</summary>
    Task<ITransactionScope> BeginAsync(DbContext primary, CancellationToken cancellationToken);

    /// <summary>
    /// 把另一个上下文加入当前事务。没有活动事务时什么也不做 ——
    /// Writer 因此可以同时支持"被用例包裹"与"单独调用"两种用法。
    /// </summary>
    Task EnlistAsync(DbContext context, CancellationToken cancellationToken);
}

/// <summary>事务作用域：显式提交，未提交即回滚。</summary>
internal interface ITransactionScope : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 实现要点：
/// 1. 事务只能由 primary 的连接发起，参与者必须先 <c>SetDbConnection</c> 换成同一个连接，
///    再 <c>UseTransaction</c>；只 UseTransaction 不换连接会报"事务属于另一个连接"。
/// 2. 不支持嵌套：嵌套在外层事务里再开一个事务，提交顺序会变得不可推理。
///    需要嵌套语义时，把两次写合并到一个事务里（这正是本次改造要的效果）。
/// 3. 回滚时吞掉异常：连接已断的情况下 Rollback 会抛，但数据本来就没提交，
///    这时再把异常抛给用户只是噪声，掩盖真正的根因。
/// </summary>
internal sealed class TransactionCoordinator : ITransactionCoordinator
{
    private readonly List<DbContext> _enlisted = [];

    private IDbContextTransaction? _transaction;

    private DbContext? _primary;

    public bool HasActiveTransaction => _transaction is not null;

    public async Task<ITransactionScope> BeginAsync(DbContext primary, CancellationToken cancellationToken)
    {
        if (_transaction is not null)
        {
            throw new InvalidOperationException(
                "同一请求内不支持嵌套事务：请把两次写操作合并到同一个事务作用域内。");
        }

        await primary.Database.OpenConnectionAsync(cancellationToken);
        _transaction = await primary.Database.BeginTransactionAsync(cancellationToken);
        _primary = primary;

        return new Scope(this);
    }

    public async Task EnlistAsync(DbContext context, CancellationToken cancellationToken)
    {
        if (_transaction is null || _primary is null)
        {
            return;
        }

        // 发起方本身已在事务中；重复加入会让 EF 抛"该上下文已参与事务"
        if (ReferenceEquals(context, _primary) || _enlisted.Contains(context))
        {
            return;
        }

        var connection = _primary.Database.GetDbConnection();

        // 关键顺序：参与方很可能在加入之前已经跑过查询（连接已打开）。
        // 连接打开时直接 SetDbConnection 会被 EF 拒绝，必须先把它自己的连接关掉，
        // 再挂到事务发起方的连接上 —— 两个连接不是同一个，SQL Server 不允许跨连接共享事务。
        if (!ReferenceEquals(context.Database.GetDbConnection(), connection))
        {
            if (context.Database.GetDbConnection().State != ConnectionState.Closed)
            {
                await context.Database.CloseConnectionAsync();
            }

            context.Database.SetDbConnection(connection);
        }

        await context.Database.UseTransactionAsync(_transaction.GetDbTransaction(), cancellationToken);
        _enlisted.Add(context);
    }

    private async Task CommitAsync(CancellationToken cancellationToken)
    {
        var transaction = _transaction;

        if (transaction is null)
        {
            return;
        }

        await transaction.CommitAsync(cancellationToken);
        Clear();

        await transaction.DisposeAsync();
    }

    private async Task RollbackAsync()
    {
        var transaction = _transaction;
        Clear();

        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.RollbackAsync();
        }
        catch
        {
            // 连接已断时回滚会抛；数据本就未提交，这里吞掉以免掩盖真正的根因
        }

        await transaction.DisposeAsync();
    }

    private void Clear()
    {
        _transaction = null;
        _primary = null;
        _enlisted.Clear();
    }

    private sealed class Scope(TransactionCoordinator owner) : ITransactionScope
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await owner.CommitAsync(cancellationToken);
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_committed)
            {
                await owner.RollbackAsync();
            }
        }
    }
}
