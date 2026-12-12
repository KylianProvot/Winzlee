using Filee.Core.Conversion;
using Filee.Core.Presets;
using Filee.Engines.Office;
using Filee.Engines.Hwp.Hwpx.Docx;
using static Filee.Engines.Tests.DocxBuilder;
namespace Filee.Engines.Tests;
public class OpenDocumentTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    [Fact]
    public async Task Docx_open_for_editing_converts_to_hwpx_without_changing_source()
    {
        var builder = new DocxBuilder();
        builder.Paragraph(P(R("Winzlee document ouvert")));
        var path = builder.Save(Path.Combine(fx.NewFolder(), "open.docx"));
        var before = File.ReadAllBytes(path);
        using (var editor = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "hwpx" });
            Assert.Equal(JobState.Completed, job.State);
            Assert.Single(job.Outputs);
        }
        Assert.Equal(before, File.ReadAllBytes(path));
    }
    [Fact]
    public async Task Docx_open_for_editing_converts_to_a_real_pdf()
    {
        var builder = new DocxBuilder();
        builder.Paragraph(P(R("Winzlee DOCX PDF")));
        var path = builder.Save(Path.Combine(fx.NewFolder(), "pdf-open.docx"));
        using var editor = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "pdf" });
        Assert.True(job.State == JobState.Completed, string.Join("; ", job.Files.Select(f => f.ErrorKey + " " + f.ErrorDetail)));
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Assert.Single(job.Outputs)).Take(8).ToArray()));
    }

    [Fact]
    public async Task Exclusive_lock_produces_an_actionable_error()
    {
        if (!OperatingSystem.IsWindows()) return;
        var builder = new DocxBuilder();
        builder.Paragraph(P(R("Locked document")));
        var path = builder.Save(Path.Combine(fx.NewFolder(), "locked-job.docx"));
        using var editor = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "hwpx" });
        Assert.Equal("error.file_in_use", Assert.Single(job.Files).ErrorKey);
        Assert.Empty(job.Outputs);
    }

    [Fact]
    public void Exclusive_lock_is_respected_and_file_can_be_read_after_release()
    {
        if (!OperatingSystem.IsWindows()) return;
        var builder = new DocxBuilder();
        builder.Paragraph(P(R("Document verrouille")));
        var path = builder.Save(Path.Combine(fx.NewFolder(), "locked.docx"));
        using (var editor = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => OfficePackage.OpenRead(path));
        using var zip = OfficePackage.OpenRead(path);
        Assert.NotNull(zip.GetEntry("word/document.xml"));
    }
}
