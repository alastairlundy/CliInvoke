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
///     Reads the child shell's own standard descriptors back through marker files. The
///     child's output goes to the null device, so redirected streams cannot inspect them.
/// </summary>
public class NullStandardHandlesLinuxMechanismTests
{
    [Test]
    public async Task NullHandleChild_StandardDescriptors_PointAtNullDevice()
    {
        SkipTestIfNotLinux();

        string? sh = ProcessTestHelper.ResolveOnPath("sh");
        if (sh is null)
            throw new SkipTestException("A POSIX shell (sh) is not available on PATH.");

        string markerDir = Path.Combine(Path.GetTempPath(),
            "CliInvoke.NullHandleFdTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(markerDir);
        string stdoutMarker = Path.Combine(markerDir, "fd1.txt");
        string stderrMarker = Path.Combine(markerDir, "fd2.txt");

        // $$ is the shell's own process id, so readlink reports the shell's descriptors
        // instead of the descriptor the shell gives readlink for this command.
        const string script = "readlink /proc/$$/fd/1 > \"$1\"; readlink /proc/$$/fd/2 > \"$2\"";

        try
        {
            ProcessResult result = await CliRun.RunAsync(
                sh,
                ["-c", script, "sh", stdoutMarker, stderrMarker],
                timeoutTimeSpan: TimeSpan.FromSeconds(15),
                nullStandardHandles: true).ConfigureAwait(true);

            await Assert.That(result.ExitCode).IsEqualTo(0);

            string stdoutTarget =
                (await File.ReadAllTextAsync(stdoutMarker).ConfigureAwait(true)).Trim();
            string stderrTarget =
                (await File.ReadAllTextAsync(stderrMarker).ConfigureAwait(true)).Trim();

            await Assert.That(stdoutTarget).IsEqualTo("/dev/null");
            await Assert.That(stderrTarget).IsEqualTo("/dev/null");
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

    private static void SkipTestIfNotLinux()
    {
        if (!OperatingSystem.IsLinux())
            throw new SkipTestException("This test reads /proc and runs on Linux only.");
    }
}
#endif
