namespace VnEinvoice.Core.Models;

public enum TaxFilingStatus { Unknown, Draft, Submitted, Accepted, Rejected }

public sealed class TaxFiling
{
    public Guid AccountId { get; set; }
    public string DeclarationCode { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    public TaxFilingStatus Status { get; set; } = TaxFilingStatus.Unknown;
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public string? XmlPath { get; set; }
    public string? PdfPath { get; set; }
}

public enum SyncJobStatus { Pending, Running, Completed, PartiallyCompleted, Failed, Cancelled }

public sealed class SyncJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public SyncJobStatus Status { get; set; } = SyncJobStatus.Pending;
    public int CompletedCount { get; set; }
    public int FailedCount { get; set; }
    public string? LastErrorCode { get; set; }
}
