using VnEinvoice.Core.Models;

namespace VnEinvoice.Application;

public sealed class JobRunner(IWorkspaceStore store, IXmlInvoiceParser parser, IInvoiceStorage storage)
{
    public async Task RunImportAsync(BatchJob job, AccountProfile account, IProgress<JobProgress>? progress, CancellationToken ct)
    {
        if (job.AccountId != account.Id) throw new InvalidDataException("Doanh nghiệp của công việc không khớp.");
        job.Status = SyncJobStatus.Running;
        await store.SaveJobAsync(job, CancellationToken.None);
        try
        {
            foreach (var file in job.Files.Where(f => !f.Done))
            {
                ct.ThrowIfCancellationRequested();
                file.Error = "";
                try
                {
                    var info = new FileInfo(file.Path);
                    if (info.Length > 20 * 1024 * 1024) throw new InvalidDataException("XML vượt giới hạn 20 MB.");
                    await ImportXmlAsync(await File.ReadAllBytesAsync(file.Path, ct), account, ct);
                    file.Done = true;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    file.Error = ex is InvalidDataException ? ex.Message : "Không đọc/lưu được XML. Kiểm tra định dạng và quyền truy cập.";
                }
                await store.SaveJobAsync(job, CancellationToken.None);
                progress?.Report(new JobProgress(job.Summary, job.Completed + job.Failed, job.Files.Count));
            }
            job.Status = job.Failed == 0 ? SyncJobStatus.Completed : job.Completed == 0 ? SyncJobStatus.Failed : SyncJobStatus.PartiallyCompleted;
        }
        catch (OperationCanceledException) { job.Status = SyncJobStatus.Cancelled; }
        catch { job.Status = SyncJobStatus.Failed; throw; }
        finally { await store.SaveJobAsync(job, CancellationToken.None); }
    }

    /// <summary>Đọc, lưu file bất biến và ghi database một XML; XML đã nhập (cùng SHA-256) không tạo bản ghi mới.</summary>
    public async Task<StoredInvoice> ImportXmlAsync(byte[] bytes, AccountProfile account, CancellationToken ct)
    {
        var invoice = parser.Parse(bytes, account);
        invoice.Detail.SourceXmlPath = await storage.StoreXmlAsync(bytes, invoice, account.TaxCode, ct);
        await store.SaveInvoiceAsync(invoice, ct);
        return invoice;
    }

    public async Task RecoverAsync(CancellationToken ct = default)
    {
        foreach (var job in (await store.JobsAsync(ct)).Where(j => j.Status is SyncJobStatus.Running or SyncJobStatus.Pending))
        {
            job.Status = SyncJobStatus.Cancelled;
            await store.SaveJobAsync(job, ct);
        }
    }
}
