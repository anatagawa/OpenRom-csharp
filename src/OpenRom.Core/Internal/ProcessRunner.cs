// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Diagnostics;
using System.Text;

namespace OpenRom.Core.Internal;

internal sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool Killed);

internal static class ProcessRunner
{
    private static readonly string[] LineBreaks = ["\r\n", "\n", "\r"];

    public static string[] SplitLines(string text) => text.Split(LineBreaks, StringSplitOptions.None);

    /// <summary>
    /// Runs an external tool and waits for it. <paramref name="onLine"/> receives stdout and
    /// stderr lines as they arrive (a lone '\r' counts as a line break, which is how chdman and
    /// friends report progress). <paramref name="shouldStop"/> is polled to kill the process.
    /// </summary>
    public static ProcessResult Run(
        string executable,
        IEnumerable<string> arguments,
        Action<string>? onLine = null,
        Func<bool>? shouldStop = null,
        Encoding? encoding = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (encoding != null)
        {
            psi.StandardOutputEncoding = encoding;
            psi.StandardErrorEncoding = encoding;
        }
        foreach (var arg in arguments) psi.ArgumentList.Add(arg);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var gate = new object();
        var killed = false;

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => Collect(stdout, e.Data);
        process.ErrorDataReceived += (_, e) => Collect(stderr, e.Data);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        while (!process.WaitForExit(100))
        {
            if (shouldStop != null && shouldStop() && !killed)
            {
                killed = true;
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Already exited
                }
            }
        }
        process.WaitForExit(); // flush the async readers

        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString(), killed);

        void Collect(StringBuilder target, string? line)
        {
            if (line == null) return;
            lock (gate)
            {
                target.Append(line).Append('\n');
                onLine?.Invoke(line);
            }
        }
    }
}
