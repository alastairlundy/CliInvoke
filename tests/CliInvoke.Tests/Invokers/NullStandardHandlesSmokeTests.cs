/*
    CliInvoke.Tests
    Copyright (C) 2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#if NET11_0
using TUnit.Core.Exceptions;

namespace CliInvoke.Tests.Invokers;

/// <summary>
///     Starts null-handle children on the CI legs without /proc introspection and checks
///     that they run to completion and write a marker file.
/// </summary>
public class NullStandardHandlesSmokeTests
{
    [Test]
    public async Task NullHandleChild_WritesMarkerAndExitsCleanly()
    {
        SkipTestIfNotWindowsOrMacOS();

        string markerDir = Path.Combine(Path.GetTempPath(),
            "CliInvoke.NullHandleSmokeTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(markerDir);
        string marker = Path.Combine(markerDir, "ran.txt");

        try
        {
            ProcessResult result;
            if (OperatingSystem.IsWindows())
            {
                result = await CliRun.RunAsync(
                    "cmd",
                    $"/c echo ran > \"{marker}\"",
                    timeoutTimeSpan: TimeSpan.FromSeconds(15),
                    nullStandardHandles: true).ConfigureAwait(true);
            }
            else
            {
                string? sh = ProcessTestHelper.ResolveOnPath("sh");
                if (sh is null)
                    throw new SkipTestException("A POSIX shell (sh) is not available on PATH.");

                result = await CliRun.RunAsync(
                    sh,
                    ["-c", "echo ran > \"$1\"", "sh", marker],
                    timeoutTimeSpan: TimeSpan.FromSeconds(15),
                    nullStandardHandles: true).ConfigureAwait(true);
            }

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.Canceled).IsFalse();
            await Assert.That(File.Exists(marker)).IsTrue();
            await Assert.That((await File.ReadAllTextAsync(marker).ConfigureAwait(true)).Trim())
                .IsEqualTo("ran");
        }
        finally
        {
            try
            {
                Directory.Delete(markerDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    [Test]
    public async Task FireAndForget_WithNullHandles_StartsQuietChild()
    {
        SkipTestIfNotWindowsOrMacOS();

        (string target, string arguments) = OperatingSystem.IsWindows()
            ? ("cmd", "/c exit 0")
            : ("sh", "-c exit");

        int processId = CliRun.FireAndForget(target, arguments, nullStandardHandles: true);

        await Assert.That(processId).IsGreaterThan(0);
    }

    private static void SkipTestIfNotWindowsOrMacOS()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            throw new SkipTestException("This smoke test runs on the Windows and macOS legs.");
    }
}
#endif
