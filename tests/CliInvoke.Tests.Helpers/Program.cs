using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Echo-args mode for escaping tests: print each subsequent argument to stdout,
// newline-delimited, then exit. This lets a test verify that the OS actually parsed
// the produced command line back into the original values.
if (args.Length >= 1 && string.Equals(args[0], "echo-args", StringComparison.Ordinal))
{
    Stream stdout = Console.OpenStandardOutput();
    for (int i = 1; i < args.Length; i++)
    {
        byte[] argBytes = Encoding.UTF8.GetBytes(args[i]);
        stdout.Write(argBytes, 0, argBytes.Length);
        stdout.WriteByte((byte)'\n');
    }
    stdout.Flush();
    return 0;
}

// Echo-env mode for environment-variable delivery tests: print the value of the named
// environment variable to stdout, then exit. Exit code 1 signals that the variable was
// absent, letting a test distinguish "variable missing" from "variable delivered empty".
if (args.Length == 2 && string.Equals(args[0], "echo-env", StringComparison.Ordinal))
{
    string? value = Environment.GetEnvironmentVariable(args[1]);
    Stream stdout = Console.OpenStandardOutput();
    byte[] valueBytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
    await stdout.WriteAsync(valueBytes).ConfigureAwait(true);
    await stdout.FlushAsync().ConfigureAwait(true);
    return value is null ? 1 : 0;
}

// Write-close-sleep mode for cancellation-contract tests: write the given text to
// stdout, flush, close the NATIVE stdout and stderr handles (which signal end-of-file
// to the reading pipes), then sleep. The managed streams returned by
// Console.OpenStandardOutput and Console.OpenStandardError do not release their OS
// handles on Close, so the handles are closed directly for the reader to see
// end-of-file while this child stays alive. Both handles must close: the buffered
// capture drains both pipes and completes only when both reach end-of-file.
if (args.Length == 3 && string.Equals(args[0], "write-close-sleep", StringComparison.Ordinal))
{
    Stream stdout = Console.OpenStandardOutput();
    byte[] textBytes = Encoding.UTF8.GetBytes(args[1]);
    await stdout.WriteAsync(textBytes).ConfigureAwait(true);
    await stdout.FlushAsync().ConfigureAwait(true);

    if (!int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int closeSleepSeconds))
    {
        throw new ArgumentException(
            $"Third argument must be an integer (sleep duration in seconds), got: '{args[2]}'.",
            nameof(args));
    }

    NativeStdio.CloseStdio();

    await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(closeSleepSeconds)).ConfigureAwait(true);
    return 0;
}

string markerPath = args.Length >= 1 ? args[0] : throw new ArgumentException(
    "Expected at least 2 arguments: <markerFilePath> <sleepSeconds>", nameof(args));

if (!int.TryParse(args.Length >= 2 ? args[1] : null, NumberStyles.None,
        CultureInfo.InvariantCulture, out int sleepSeconds))
{
    throw new ArgumentException(
        $"Second argument must be an integer (sleep duration in seconds), got: '{args.ElementAtOrDefault(1)}'.",
        nameof(args));
}

string? parentDir = Path.GetDirectoryName(markerPath);
if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
{
    throw new DirectoryNotFoundException(
        $"Marker file parent directory does not exist: {parentDir}");
}

Console.CancelKeyPress += (_, e) =>
{
    WriteMarker();
    e.Cancel = false;
};

// On Unix, ProcessWrapper.SendInterruptSignalAsync sends SIGTERM first, not SIGINT.
// Register a POSIX handler so the marker is written regardless of signal type.
if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD())
{
    PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
        WriteMarker();
        context.Cancel = false;
    });

    // Publish readiness only after the handler is armed. A caller that cancels immediately
    // after Start would otherwise deliver SIGTERM while the CLR is still starting, killing
    // the child before it can handle the signal and write its marker.
    File.WriteAllText($"{markerPath}.ready", string.Empty);
}

await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(sleepSeconds)).ConfigureAwait(true);

return 0;

void WriteMarker() => File.WriteAllText(markerPath, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));

internal static class NativeStdio
{
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    /// <summary>
    ///     Closes the native stdout and stderr handles so a reading parent sees
    ///     end-of-file on both pipes while this child is still running. The managed
    ///     streams returned by <c>Console.OpenStandardOutput</c> and
    ///     <c>Console.OpenStandardError</c> do not release their OS handles on
    ///     <see cref="Stream.Close()" />, so the handles are closed directly.
    /// </summary>
    internal static void CloseStdio()
    {
        if (OperatingSystem.IsWindows())
        {
            CloseStdHandle(StdOutputHandle);
            CloseStdHandle(StdErrorHandle);
        }
        else
        {
            _ = close(1);
            _ = close(2);
        }
    }

    private static void CloseStdHandle(int stdHandleNumber)
    {
        nint stdHandle = GetStdHandle(stdHandleNumber);
        if (stdHandle != 0 && stdHandle != -1)
            CloseHandle(stdHandle);
    }
}
