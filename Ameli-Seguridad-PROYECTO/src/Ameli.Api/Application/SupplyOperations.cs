using Ameli.Api.Domain;
using Ameli.Api.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ameli.Api.Application;

public interface ISupplyTransaction : IAsyncDisposable { Task CommitAsync(CancellationToken ct); }
public interface ISupplyTransactions { Task<ISupplyTransaction> BeginAsync(Actor actor, CancellationToken ct); }
public sealed class SupplyTransactions(SqlSecurityTransaction transactions) : ISupplyTransactions
{
    public async Task<ISupplyTransaction> BeginAsync(Actor actor, CancellationToken ct) => new Scope(await transactions.BeginAsync(
        ["ameli:catalogs", "ameli:orders", "ameli:supply", SqlSecurityTransaction.User(actor.UserId)], ct));
    private sealed class Scope(IDbContextTransaction transaction) : ISupplyTransaction
    {
        public Task CommitAsync(CancellationToken ct) => transaction.CommitAsync(ct);
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
public interface ISupplyAudit { void Record(SecurityEvent entry); }
public sealed class SupplyAudit(SecurityDbContext db) : ISupplyAudit
{
    public void Record(SecurityEvent entry) => db.Events.Add(entry);
}
