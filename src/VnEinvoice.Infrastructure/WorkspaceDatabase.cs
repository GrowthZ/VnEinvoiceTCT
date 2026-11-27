using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;

namespace VnEinvoice.Infrastructure;

public sealed class WorkspaceDatabase : IWorkspaceStore
{
    public string DatabasePath { get; }
    public WorkspaceDatabase(string root)
    {
        Directory.CreateDirectory(root);
        DatabasePath = Path.Combine(root, "workspace.db");
    }
    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, ForeignKeys = true, Pooling = false }.ToString());
        db.Open();
        db.Execute("PRAGMA busy_timeout=10000;");
        return db;
    }
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        using var db = Open();
        await db.ExecuteAsync(new CommandDefinition("PRAGMA journal_mode=WAL;", cancellationToken: ct));
        var version = db.ExecuteScalar<int>("PRAGMA user_version;");
        if (version > 3) throw new InvalidDataException("Database được tạo bởi phiên bản phần mềm mới hơn.");
        if (version == 0) await CreateV1(db, ct);
        if (version <= 1) await UpgradeDownloads(db, ct);
        if (version <= 2)
        {
            using var tx = db.BeginTransaction();
            await db.ExecuteAsync(new CommandDefinition("ALTER TABLE Accounts ADD COLUMN IdentityCode TEXT NOT NULL DEFAULT ''; PRAGMA user_version=3;", transaction: tx, cancellationToken: ct));
            tx.Commit();
        }
    }
    private static async Task CreateV1(SqliteConnection db, CancellationToken ct)
    {
        using var tx = db.BeginTransaction();
        await db.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE Accounts(Id TEXT PRIMARY KEY, TaxCode TEXT NOT NULL UNIQUE, BusinessName TEXT NOT NULL, RegisteredAddress TEXT NOT NULL, CreatedAtUtc TEXT NOT NULL);
            CREATE TABLE Credentials(AccountId TEXT NOT NULL REFERENCES Accounts(Id) ON DELETE CASCADE, Portal INTEGER NOT NULL, LoginName TEXT NOT NULL, EncryptedPassword TEXT NOT NULL, PRIMARY KEY(AccountId,Portal));
            CREATE TABLE Invoices(Id TEXT PRIMARY KEY, AccountId TEXT NOT NULL REFERENCES Accounts(Id) ON DELETE CASCADE, Hash TEXT NOT NULL, InvoiceKey TEXT NOT NULL, IssueDate TEXT NOT NULL, Direction INTEGER NOT NULL, Payload TEXT NOT NULL, UNIQUE(AccountId,Hash), UNIQUE(AccountId,InvoiceKey));
            CREATE INDEX IX_Invoices_AccountDate ON Invoices(AccountId,IssueDate,Direction);
            CREATE TABLE InvoiceItems(InvoiceId TEXT NOT NULL REFERENCES Invoices(Id) ON DELETE CASCADE, LineNumber INTEGER NOT NULL, Payload TEXT NOT NULL, PRIMARY KEY(InvoiceId,LineNumber));
            CREATE TABLE InvoiceRelations(InvoiceId TEXT NOT NULL REFERENCES Invoices(Id) ON DELETE CASCADE, RelatedKey TEXT NOT NULL, PRIMARY KEY(InvoiceId,RelatedKey));
            CREATE TABLE Documents(Id TEXT PRIMARY KEY, AccountId TEXT NOT NULL REFERENCES Accounts(Id) ON DELETE CASCADE, InvoiceId TEXT REFERENCES Invoices(Id) ON DELETE CASCADE, Kind TEXT NOT NULL, Path TEXT NOT NULL, Hash TEXT NOT NULL, UNIQUE(AccountId,Kind,Hash));
            CREATE TABLE TaxFilings(Id TEXT PRIMARY KEY, AccountId TEXT NOT NULL REFERENCES Accounts(Id) ON DELETE CASCADE, Hash TEXT NOT NULL, Payload TEXT NOT NULL, UNIQUE(AccountId,Hash));
            CREATE TABLE Jobs(Id TEXT PRIMARY KEY, AccountId TEXT NOT NULL REFERENCES Accounts(Id) ON DELETE CASCADE, CreatedUtc TEXT NOT NULL, Payload TEXT NOT NULL);
            CREATE TABLE AuditEvents(Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId TEXT, Event TEXT NOT NULL, CreatedUtc TEXT NOT NULL);
            CREATE TABLE MisaMappings(AccountId TEXT PRIMARY KEY REFERENCES Accounts(Id) ON DELETE CASCADE, Payload TEXT NOT NULL);
            PRAGMA user_version=1;
            """, transaction: tx, cancellationToken: ct));
        tx.Commit();
    }
    private static async Task UpgradeDownloads(SqliteConnection db, CancellationToken ct)
    {
        using var tx = db.BeginTransaction();
        await db.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE DownloadJobs(Id TEXT PRIMARY KEY,AccountId TEXT NOT NULL REFERENCES Accounts(Id) ON DELETE CASCADE,CreatedAt TEXT NOT NULL,Payload TEXT NOT NULL,UNIQUE(Id,AccountId));
            CREATE TABLE DownloadJobItems(Id TEXT PRIMARY KEY,JobId TEXT NOT NULL,AccountId TEXT NOT NULL,Identity TEXT NOT NULL,Direction INTEGER NOT NULL,Status INTEGER NOT NULL,Payload TEXT NOT NULL,
                FOREIGN KEY(JobId,AccountId) REFERENCES DownloadJobs(Id,AccountId) ON DELETE CASCADE,UNIQUE(JobId,Identity,Direction));
            CREATE INDEX IX_DownloadItems_AccountJob ON DownloadJobItems(AccountId,JobId,Status);
            PRAGMA user_version=2;
            """, transaction: tx, cancellationToken: ct));
        tx.Commit();
    }
    public async Task<List<AccountProfile>> AccountsAsync(CancellationToken ct = default)
    {
        using var db = Open();
        var rows = await db.QueryAsync(new CommandDefinition("SELECT * FROM Accounts ORDER BY BusinessName", cancellationToken: ct));
        var result = new List<AccountProfile>();
        foreach (var r in rows)
        {
            var account = new AccountProfile { Id = Guid.Parse((string)r.Id), TaxCode = r.TaxCode, IdentityCode = r.IdentityCode, BusinessName = r.BusinessName, RegisteredAddress = r.RegisteredAddress, CreatedAtUtc = DateTimeOffset.Parse((string)r.CreatedAtUtc) };
            account.Credentials = (await db.QueryAsync<PortalCredential>(new CommandDefinition("SELECT Portal,LoginName,EncryptedPassword FROM Credentials WHERE AccountId=@id", new { id = account.Id.ToString() }, cancellationToken: ct))).ToList();
            result.Add(account);
        }
        return result;
    }
    public async Task SaveAccountsAsync(IEnumerable<AccountProfile> accounts, CancellationToken ct = default)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        try
        {
            foreach (var a in accounts)
            {
                AccountValidation.Validate(a);
                await db.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO Accounts(Id,TaxCode,BusinessName,RegisteredAddress,CreatedAtUtc,IdentityCode) VALUES(@id,@TaxCode,@BusinessName,@RegisteredAddress,@created,@IdentityCode)
                    ON CONFLICT(Id) DO UPDATE SET TaxCode=excluded.TaxCode,BusinessName=excluded.BusinessName,RegisteredAddress=excluded.RegisteredAddress,IdentityCode=excluded.IdentityCode;
                    """, new { id = a.Id.ToString(), a.TaxCode, a.BusinessName, a.RegisteredAddress, created = a.CreatedAtUtc.ToString("O"), a.IdentityCode }, tx, cancellationToken: ct));
                foreach (var c in a.Credentials)
                    await db.ExecuteAsync(new CommandDefinition("""
                        INSERT INTO Credentials VALUES(@id,@Portal,@LoginName,@EncryptedPassword)
                        ON CONFLICT(AccountId,Portal) DO UPDATE SET LoginName=excluded.LoginName,EncryptedPassword=excluded.EncryptedPassword
                        """, new { id = a.Id.ToString(), c.Portal, c.LoginName, c.EncryptedPassword }, tx, cancellationToken: ct));
                await Audit(db, tx, a.Id, "AccountSaved", ct);
            }
            tx.Commit();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { throw new InvalidDataException("MST đã tồn tại hoặc dữ liệu liên kết không hợp lệ.", ex); }
    }
    public async Task DeleteAccountAsync(Guid id, CancellationToken ct = default)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        await db.ExecuteAsync(new CommandDefinition("DELETE FROM Accounts WHERE Id=@id", new { id = id.ToString() }, tx, cancellationToken: ct));
        await Audit(db, tx, id, "AccountDeletedOriginalFilesRetained", ct);
        tx.Commit();
    }
    public async Task<List<StoredInvoice>> InvoicesAsync(Guid accountId, CancellationToken ct = default)
    {
        // shortcut: filters/page sorting use an account snapshot in RAM; move to SQL paging when large-workspace benchmarks require it.
        using var db = Open();
        var rows = await db.QueryAsync<string>(new CommandDefinition("SELECT Payload FROM Invoices WHERE AccountId=@id ORDER BY IssueDate DESC", new { id = accountId.ToString() }, cancellationToken: ct));
        return rows.Select(r => JsonSerializer.Deserialize<StoredInvoice>(r)!).ToList();
    }
    public async Task<bool> SaveInvoiceAsync(StoredInvoice invoice, CancellationToken ct = default)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        var d = invoice.Detail;
        var accountId = d.AccountId.ToString();
        var key = $"{d.SellerTaxCode}|{d.InvoiceTemplate}|{d.InvoiceSymbol}|{d.InvoiceNumber}|{d.IssueDate.Year}";
        if (await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM Invoices WHERE AccountId=@accountId AND Hash=@Hash", new { accountId, invoice.Hash }, tx, cancellationToken: ct)) > 0) return false;
        if (await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM Invoices WHERE AccountId=@accountId AND InvoiceKey=@key", new { accountId, key }, tx, cancellationToken: ct)) > 0)
            throw new InvalidDataException("Hóa đơn cùng ký hiệu/số đã tồn tại nhưng XML khác. Cần đối soát, không ghi đè.");
        await db.ExecuteAsync(new CommandDefinition("INSERT INTO Invoices VALUES(@Id,@accountId,@Hash,@key,@date,@Direction,@payload)", new { invoice.Id, accountId, invoice.Hash, key, date = d.IssueDate.ToString("yyyy-MM-dd"), invoice.Direction, payload = JsonSerializer.Serialize(invoice) }, tx, cancellationToken: ct));
        for (var n = 0; n < d.Items.Count; n++)
            await db.ExecuteAsync(new CommandDefinition("INSERT INTO InvoiceItems VALUES(@Id,@n,@payload)", new { invoice.Id, n, payload = JsonSerializer.Serialize(d.Items[n]) }, tx, cancellationToken: ct));
        if (!string.IsNullOrEmpty(d.RelatedInvoiceKey))
            await db.ExecuteAsync(new CommandDefinition("INSERT INTO InvoiceRelations VALUES(@Id,@key)", new { invoice.Id, key = d.RelatedInvoiceKey }, tx, cancellationToken: ct));
        await db.ExecuteAsync(new CommandDefinition("INSERT INTO Documents VALUES(@Id,@accountId,@Id,'XML',@path,@Hash)", new { invoice.Id, accountId, path = d.SourceXmlPath, invoice.Hash }, tx, cancellationToken: ct));
        await Audit(db, tx, d.AccountId, "InvoiceImported", ct); tx.Commit(); return true;
    }
    public async Task SaveJobAsync(BatchJob job, CancellationToken ct = default)
    {
        using var db = Open();
        await db.ExecuteAsync(new CommandDefinition("INSERT INTO Jobs VALUES(@Id,@accountId,@created,@payload) ON CONFLICT(Id) DO UPDATE SET Payload=excluded.Payload", new { job.Id, accountId = job.AccountId.ToString(), created = job.CreatedUtc.ToString("O"), payload = JsonSerializer.Serialize(job) }, cancellationToken: ct));
    }
    public async Task<List<BatchJob>> JobsAsync(CancellationToken ct = default)
    {
        using var db = Open();
        return (await db.QueryAsync<string>(new CommandDefinition("SELECT Payload FROM Jobs ORDER BY CreatedUtc DESC", cancellationToken: ct))).Select(p => JsonSerializer.Deserialize<BatchJob>(p)!).ToList();
    }
    public async Task<List<FilingRecord>> FilingsAsync(Guid id, CancellationToken ct = default)
    {
        using var db = Open();
        return (await db.QueryAsync<string>(new CommandDefinition("SELECT Payload FROM TaxFilings WHERE AccountId=@id", new { id = id.ToString() }, cancellationToken: ct))).Select(p => JsonSerializer.Deserialize<FilingRecord>(p)!).ToList();
    }
    public async Task SaveFilingAsync(FilingRecord filing, CancellationToken ct = default)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        await db.ExecuteAsync(new CommandDefinition("INSERT INTO TaxFilings VALUES(@Id,@accountId,@Hash,@payload) ON CONFLICT(AccountId,Hash) DO UPDATE SET Payload=excluded.Payload", new { filing.Id, accountId = filing.AccountId.ToString(), filing.Hash, payload = JsonSerializer.Serialize(filing) }, tx, cancellationToken: ct));
        await Audit(db, tx, filing.AccountId, filing.Source == FilingRecord.EtaxSource ? "FilingSavedPortalStatus" : "FilingSavedUserStatus", ct); tx.Commit();
    }
    public async Task<List<MisaMapping>> MappingsAsync(Guid id)
    {
        using var db = Open();
        var payload = await db.QuerySingleOrDefaultAsync<string>("SELECT Payload FROM MisaMappings WHERE AccountId=@id", new { id = id.ToString() });
        return payload is null ? [] : JsonSerializer.Deserialize<List<MisaMapping>>(payload)!;
    }
    public async Task SaveMappingsAsync(Guid id, IEnumerable<MisaMapping> mappings)
    {
        using var db = Open();
        await db.ExecuteAsync("INSERT INTO MisaMappings VALUES(@id,@payload) ON CONFLICT(AccountId) DO UPDATE SET Payload=excluded.Payload", new { id = id.ToString(), payload = JsonSerializer.Serialize(mappings) });
    }
    private static Task Audit(SqliteConnection db, SqliteTransaction tx, Guid id, string action, CancellationToken ct) => db.ExecuteAsync(new CommandDefinition("INSERT INTO AuditEvents(AccountId,Event,CreatedUtc) VALUES(@id,@action,@time)", new { id = id.ToString(), action, time = DateTime.UtcNow.ToString("O") }, tx, cancellationToken: ct));

    public void Backup(string path)
    {
        if (File.Exists(path)) throw new InvalidDataException("File sao lưu đã tồn tại. Vui lòng chọn tên mới.");
        using var source = Open();
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        target.Open(); source.BackupDatabase(target);
    }
    public void Restore(string path)
    {
        if (Path.GetFullPath(path).Equals(Path.GetFullPath(DatabasePath), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Không thể khôi phục từ chính database hiện tại.");
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        source.Open();
        if (source.ExecuteScalar<string>("PRAGMA integrity_check") != "ok" || source.ExecuteScalar<int>("PRAGMA user_version") is not (1 or 2 or 3))
            throw new InvalidDataException("Bản sao lưu không hợp lệ hoặc không đúng phiên bản.");
        if (source.Query("PRAGMA foreign_key_check").Any()) throw new InvalidDataException("Bản sao lưu có dữ liệu liên kết không hợp lệ.");
        foreach (var table in new[] { "Accounts", "Credentials", "Invoices", "InvoiceItems", "InvoiceRelations", "Documents", "TaxFilings", "Jobs", "AuditEvents", "MisaMappings" })
            if (source.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@table", new { table }) != 1) throw new InvalidDataException("Bản sao lưu thiếu bảng dữ liệu.");
        if (source.ExecuteScalar<int>("PRAGMA user_version") >= 2)
            foreach (var table in new[] { "DownloadJobs", "DownloadJobItems" })
                if (source.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@table", new { table }) != 1) throw new InvalidDataException("Bản sao lưu thiếu bảng hàng đợi tải.");
        Backup(DatabasePath + ".before-restore-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
        using var target = Open(); source.BackupDatabase(target);
    }
}
