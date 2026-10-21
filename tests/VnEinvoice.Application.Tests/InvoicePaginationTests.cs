using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class InvoicePaginationTests
{
    [Fact]
    public async Task CollectAsync_MultiplePages_PreservesOrderAndPassesCursor()
    {
        var cursors = new List<string?>();
        using var cancellation = new CancellationTokenSource();

        var result = await InvoicePagination.CollectAsync((cursor, ct) =>
        {
            Assert.Equal(cancellation.Token, ct);
            cursors.Add(cursor);
            return Task.FromResult(cursor == null
                ? new InvoicePage([new() { Id = "invoice-1" }], "page-2", 2, false)
                : new InvoicePage([new() { Id = "invoice-2" }], null, 2, true));
        }, cancellation.Token);

        Assert.Equal(new string?[] { null, "page-2" }, cursors);
        Assert.Equal(new[] { "invoice-1", "invoice-2" }, result.Select(i => i.Id));
    }

    [Fact]
    public async Task CollectAsync_UnknownTotal_RequiresVerifiedEnd()
    {
        var result = await InvoicePagination.CollectAsync((_, _) =>
            Task.FromResult(new InvoicePage([new() { Id = "invoice-1" }], null, null, true)), default);

        Assert.Equal("invoice-1", Assert.Single(result).Id);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("missing-id")]
    [InlineData("repeated-cursor")]
    [InlineData("missing-cursor")]
    [InlineData("premature-end")]
    [InlineData("exceeds-total")]
    public async Task CollectAsync_InconsistentPages_Throws(string scenario)
    {
        var first = new InvoicePage([new() { Id = "invoice-1" }], "page-2", 3, false);
        var second = scenario switch
        {
            "duplicate" => new InvoicePage([new() { Id = "invoice-1" }], null, 3, true),
            "missing-id" => new InvoicePage([new() { Id = " " }], null, 3, true),
            "repeated-cursor" => new InvoicePage([new() { Id = "invoice-2" }], "page-2", 3, false),
            "missing-cursor" => new InvoicePage([new() { Id = "invoice-2" }], null, 3, false),
            "premature-end" => new InvoicePage([], null, 3, true),
            "exceeds-total" => new InvoicePage([new() { Id = "invoice-2" }, new() { Id = "invoice-3" }, new() { Id = "invoice-4" }], null, 3, true),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        var calls = 0;

        await Assert.ThrowsAsync<InvalidDataException>(() => InvoicePagination.CollectAsync((_, _) =>
        {
            Assert.True(++calls <= 2, "Invalid pagination must stop without fetching a third page.");
            return Task.FromResult(calls == 1 ? first : second);
        }, default));

        Assert.Equal(2, calls);
    }

    /// <summary>Như sco-query đo 17/10/2026: nguồn thiếu (total 2) ⊆ nguồn đủ (total 3), mỗi request rơi ngẫu nhiên vào một nguồn.</summary>
    private static InvoicePage Full(string? cursor) => cursor == null
        ? new([new() { Id = "a" }, new() { Id = "b" }], "full-2", 3, false)
        : new([new() { Id = "c" }], null, 3, true);
    private static InvoicePage Partial(string? cursor) => cursor == null
        ? new([new() { Id = "a" }], "partial-2", 2, false)
        : new([new() { Id = "c" }], null, 2, true);

    [Fact]
    public async Task CollectAsync_LowerTotal_RefetchesSameCursor()
    {
        var calls = new List<string?>(); var sources = new Queue<bool>([true, false, false, true]); // true = nguồn đủ

        var result = await InvoicePagination.CollectAsync((cursor, _) => { calls.Add(cursor); return Task.FromResult(sources.Dequeue() ? Full(cursor) : Partial(cursor)); }, default);

        Assert.Equal(["a", "b", "c"], result.Select(i => i.Id));
        Assert.Equal(new string?[] { null, "full-2", "full-2", "full-2" }, calls);
    }

    [Fact]
    public async Task CollectAsync_HigherTotal_RestartsFromFirstPage()
    {
        var calls = new List<string?>(); var sources = new Queue<bool>([false, true, true, true]);

        var result = await InvoicePagination.CollectAsync((cursor, _) => { calls.Add(cursor); return Task.FromResult(sources.Dequeue() ? Full(cursor) : Partial(cursor)); }, default);

        // Trang 1 của nguồn thiếu bỏ đi; cursor của nó không dùng với nguồn đủ.
        Assert.Equal(["a", "b", "c"], result.Select(i => i.Id));
        Assert.Equal(new string?[] { null, "partial-2", null, "full-2" }, calls);
    }

    [Fact]
    public async Task CollectAsync_MinSamples_FindsFullSourceForSmallPart_AndStopsOnceBothSeen()
    {
        // Phần 1 trang: hai lần đầu đều rơi vào nguồn thiếu và tự khớp total; chỉ lấy thêm mẫu mới thấy nguồn đủ.
        var small = new InvoicePage([new() { Id = "a" }], null, 1, true); var full = new InvoicePage([new() { Id = "a" }, new() { Id = "b" }], null, 2, true);
        var responses = new Queue<InvoicePage>([small, small, full, small, full, small]);
        var fetchedBeforeSampling = -1;

        var result = await InvoicePagination.CollectAsync((_, _) => Task.FromResult(responses.Dequeue()), default, minSamples: 10,
            beforeSampling: () => { fetchedBeforeSampling = 6 - responses.Count; return Task.CompletedTask; });

        Assert.Equal(["a", "b"], result.Select(i => i.Id));
        Assert.Equal(1, fetchedBeforeSampling); // chờ ngay sau lượt đầu, trước mẫu đầu tiên
        // 3 mẫu tới khi thấy nguồn đủ, đi lại (1 phản hồi thiếu bị gọi lại); đã thấy cả hai total nên không lấy đủ 10 mẫu.
        Assert.Single(responses);
    }

    [Fact]
    public async Task CollectAsync_MinSamples_SameTotalEveryTime_TakesAllSamples()
    {
        var calls = 0;

        var result = await InvoicePagination.CollectAsync((_, _) => { calls++; return Task.FromResult(new InvoicePage([], null, 0, true)); }, default, minSamples: 10);

        Assert.Empty(result);
        Assert.Equal(10, calls);
    }

    [Fact]
    public async Task CollectAsync_Cancelled_DoesNotFetch()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InvoicePagination.CollectAsync((_, _) =>
        {
            calls++;
            return Task.FromResult(new InvoicePage([], null, 0, true));
        }, cancellation.Token));

        Assert.Equal(0, calls);
    }
}
