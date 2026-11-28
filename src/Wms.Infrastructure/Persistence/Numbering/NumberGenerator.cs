using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wms.Application.Common;
using Wms.Domain.Common;
using Wms.Infrastructure.Persistence.MasterData;

namespace Wms.Infrastructure.Persistence.Numbering;

/// <summary>
/// 单号生成实现：一条 UPDATE ... OUTPUT 同时完成「跨天重置 + 自增 + 取回」。
///
/// 为什么不在应用层做「先 SELECT 再 UPDATE」？
/// 那中间有一个窗口：两个请求同时读到 41，各自写 42，单号就重了。
/// 唯一索引能挡住，但用户看到的是"偶发报错"，而且重试还得再抢一次号。
/// 一条语句由数据库保证行锁与原子性，才是这件事的正确解法。
///
/// 为什么直接写 SQL 而不走 EF 实体？
/// EF 的"读-改-写"同样有这个窗口；而 <c>ExecuteUpdate</c> 拿不回 OUTPUT 的新值。
/// 这里只有一条语句、没有业务规则，用原生 SQL 换原子性是值得的。
///
/// 事务处理：如果调用方已经开了事务（B2 之后大多数写路径都会），
/// 命令必须显式挂到当前事务上，否则 SQL Server 会报
/// "当分配给命令的连接处于活动的 Transaction 时，必须指定事务"。
/// </summary>
internal sealed class NumberGenerator(MasterDataDbContext db) : INumberGenerator
{
    /// <summary>
    /// 一条语句完成取号。
    ///
    /// 关于 SET 子句里的 CASE：SQL Server 的 UPDATE 中，
    /// 所有右值都基于**更新前**的行值计算，所以 LastResetDate 在这里仍是旧日期，
    /// 不需要先查一次再判断。
    /// </summary>
    private const string NextNumberSql = """
        UPDATE dbo.NumberingRule
        SET LastResetDate = @today,
            CurrentValue = CASE
                WHEN ResetCycle = 1
                     AND (LastResetDate IS NULL OR LastResetDate <> @today) THEN 1
                WHEN ResetCycle = 2
                     AND (LastResetDate IS NULL
                          OR YEAR(LastResetDate) <> YEAR(@today)
                          OR MONTH(LastResetDate) <> MONTH(@today)) THEN 1
                ELSE CurrentValue + 1
            END
        OUTPUT inserted.CurrentValue, inserted.Prefix, inserted.DatePattern, inserted.SeqLength
        WHERE RuleCode = @ruleCode;
        """;

    public async Task<string> NextAsync(string ruleCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ruleCode))
        {
            throw new DomainException("单号规则编码不能为空。");
        }

        var connection = db.Database.GetDbConnection();

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = NextNumberSql;

        // 有环境事务时必须挂上去，否则会抛"必须指定事务"
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();

        command.Parameters.Add(new SqlParameter("@ruleCode", SqlDbType.NVarChar, 32) { Value = ruleCode.Trim() });
        command.Parameters.Add(new SqlParameter("@today", SqlDbType.Date) { Value = DateTime.Today });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new DomainException(
                $"单号规则 {ruleCode} 未配置。请先在 NumberingRule 表维护前缀、日期格式与流水位数。");
        }

        var current = reader.GetInt64(0);
        var prefix = reader.GetString(1);
        var datePattern = reader.GetString(2);
        var seqLength = reader.GetByte(3);

        // DatePattern 来自配置（yyyyMMdd），不是用户输入；
        // 仍用 InvariantCulture 固定格式，避免服务器区域设置把日期格式改掉
        var datePart = DateTime.Today.ToString(datePattern, CultureInfo.InvariantCulture);
        var seqPart = current.ToString($"D{seqLength}", CultureInfo.InvariantCulture);

        return $"{prefix}{datePart}{seqPart}";
    }
}
