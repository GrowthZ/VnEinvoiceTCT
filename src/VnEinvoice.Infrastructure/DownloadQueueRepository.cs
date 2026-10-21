using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

public sealed class DownloadQueueRepository(WorkspaceDatabase workspace) : IDownloadQueueRepository
{
    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = workspace.DatabasePath, ForeignKeys = true, Pooling = false }.ToString());
        db.Open(); db.Execute("PRAGMA busy_timeout=10000"); return db;
    }
    public async Task CreateAsync(DownloadJob job, CancellationToken ct)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        await db.ExecuteAsync(new CommandDefinition("INSERT INTO DownloadJobs(Id,AccountId,CreatedAt,Payload) VALUES(@Id,@accountId,@created,@payload)",
            new { job.Id, accountId = job.AccountId.ToString(), created = job.CreatedAt.ToString("O"), payload = JsonSerializer.Serialize(new { job.PortalId, job.StorageRoot, job.EnumerationVerified, job.EnumerationError }) }, tx, cancellationToken: ct));
        foreach (var item in job.Items)
        {
            if (item.AccountId != job.AccountId || item.JobId != job.Id) throw new InvalidDataException("Hóa đơn không thuộc doanh nghiệp/công việc.");
            await db.ExecuteAsync(new CommandDefinition("INSERT INTO DownloadJobItems(Id,JobId,AccountId,Identity,Direction,Status,Payload) VALUES(@Id,@JobId,@accountId,@Identity,@Direction,@Status,@payload)",
                new { item.Id, item.JobId, accountId = item.AccountId.ToString(), item.Identity, item.Direction, item.Status, payload = JsonSerializer.Serialize(item) }, tx, cancellationToken: ct));
        }
        tx.Commit();
    }
    public async Task SaveItemAsync(DownloadJobItem item, CancellationToken ct)
    {
        item.UpdatedAt = DateTimeOffset.UtcNow;
        using var db = Open();
        var changed = await db.ExecuteAsync(new CommandDefinition("UPDATE DownloadJobItems SET Status=@Status,Payload=@payload WHERE Id=@Id AND JobId=@JobId AND AccountId=@accountId AND Identity=@Identity",
            new { item.Id, item.JobId, accountId = item.AccountId.ToString(), item.Identity, item.Status, payload = JsonSerializer.Serialize(item) }, cancellationToken: ct));
        if (changed != 1) throw new InvalidDataException("Không tìm thấy mục tải đúng doanh nghiệp.");
    }
    public async Task<List<DownloadJob>> ListAsync(Guid accountId, CancellationToken ct)
    {
        using var db = Open();
        var result = new List<DownloadJob>();
        var rows = await db.QueryAsync(new CommandDefinition("SELECT Id,CreatedAt,Payload FROM DownloadJobs WHERE AccountId=@id ORDER BY CreatedAt DESC", new { id = accountId.ToString() }, cancellationToken: ct));
        foreach (var row in rows)
        {
            var job = JsonSerializer.Deserialize<DownloadJob>((string)row.Payload)!;
            job.Id = row.Id; job.AccountId = accountId; job.CreatedAt = DateTimeOffset.Parse((string)row.CreatedAt);
            job.Items = (await db.QueryAsync<string>(new CommandDefinition("SELECT Payload FROM DownloadJobItems WHERE JobId=@id AND AccountId=@accountId ORDER BY rowid", new { id = job.Id, accountId = accountId.ToString() }, cancellationToken: ct))).Select(p => JsonSerializer.Deserialize<DownloadJobItem>(p)!).ToList();
            result.Add(job);
        }
        return result;
    }
}
