using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wms.Application.Common;
using Wms.Domain.Common;

namespace Wms.Infrastructure.Persistence.Inbound;

/// <summary>
/// 入库链路的幂等键实现。与业务写共用 InboundDbContext，
/// 因此登记结果和业务单据在同一事务里提交/回滚。
/// </summary>
internal sealed class IdempotencyStore(InboundDbContext db) : IIdempotencyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<T?> TryGetAsync<T>(
        string action,
        string sourceNo,
        int? sourceLineNo,
        CancellationToken cancellationToken)
        where T : class
    {
        var row = await db.WriteIdempotency
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Action == action
                     && x.SourceNo == sourceNo
                     && x.SourceLineNo == sourceLineNo,
                cancellationToken);

        return string.IsNullOrWhiteSpace(row?.ResultJson)
            ? null
            : JsonSerializer.Deserialize<T>(row.ResultJson, JsonOptions);
    }

    public void Record(string action, string sourceNo, int? sourceLineNo, object result) =>
        db.WriteIdempotency.Add(WriteIdempotency.Create(
            action,
            sourceNo,
            sourceLineNo,
            JsonSerializer.Serialize(result, JsonOptions)));
}
