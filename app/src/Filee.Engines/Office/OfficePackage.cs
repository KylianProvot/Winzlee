using System.IO.Compression;

namespace Filee.Engines.Office;

/// <summary>Reads a saved Office package while allowing an editor to keep the document open.</summary>
internal static class OfficePackage
{
    public static ZipArchive OpenRead(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try { return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false); }
        catch { stream.Dispose(); throw; }
    }
}
