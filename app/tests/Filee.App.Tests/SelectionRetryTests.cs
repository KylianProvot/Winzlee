using Filee.App.Services;
namespace Filee.App.Tests;
public class SelectionRetryTests
{
    [Fact]
    public async Task Retries_empty_selection_until_Explorer_publishes_it()
    {
        int reads = 0;
        var result = await SelectionRetry.ReadAsync(() => ++reads == 3 ? ["document.docx"] : [], () => 10, true, () => Task.CompletedTask);
        Assert.Equal(["document.docx"], result);
        Assert.Equal(3, reads);
    }
    [Fact]
    public async Task Changing_foreground_cancels_retry_without_reading_another_window()
    {
        int reads = 0, window = 10;
        var result = await SelectionRetry.ReadAsync(() => { reads++; return []; }, () => window, true,
            () => { window = 20; return Task.CompletedTask; });
        Assert.Empty(result);
        Assert.Equal(1, reads);
    }
    [Fact]
    public async Task Persistent_empty_selection_stops_after_three_retries()
    {
        int reads = 0;
        Assert.Empty(await SelectionRetry.ReadAsync(() => { reads++; return []; }, () => 10, true, () => Task.CompletedTask));
        Assert.Equal(4, reads);
    }
    [Fact]
    public async Task Existing_selection_opens_without_delay()
    {
        var result = await SelectionRetry.ReadAsync(() => ["document.docx"], () => 10, true,
            () => throw new InvalidOperationException("Must not delay"));
        Assert.Single(result);
    }
}
