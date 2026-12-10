using OpenRom.Core;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace OpenRom.Core.Tests;

/// <summary>
/// Gives each test a scratch directory and points the OpenROM config folder at it,
/// so tests never touch the real %APPDATA%\OpenROM.
/// </summary>
public abstract class TempDirTest : IDisposable
{
    protected string TmpDir { get; }

    protected TempDirTest()
    {
        TmpDir = Directory.CreateTempSubdirectory("openrom_test_").FullName;
        AppConfig.ConfigDirectoryOverride = Path.Combine(TmpDir, "_config");
        Logger.EchoToConsole = false;
    }

    protected string InTmp(params string[] parts) => Path.Combine([TmpDir, .. parts]);

    protected string WriteText(string content, params string[] parts)
    {
        var path = InTmp(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    protected string WriteBytes(byte[] content, params string[] parts)
    {
        var path = InTmp(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose()
    {
        AppConfig.ConfigDirectoryOverride = null;
        try
        {
            Directory.Delete(TmpDir, recursive: true);
        }
        catch
        {
            // Leftover temp directory
        }
        GC.SuppressFinalize(this);
    }
}
