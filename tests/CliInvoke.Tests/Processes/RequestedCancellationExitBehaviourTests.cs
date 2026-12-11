/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Processes.Internal;

namespace CliInvoke.Tests.Processes;

/// <summary>
///     Tests for RequestedCancellationExitBehaviour when the caller cancels the token.
/// </summary>
public class RequestedCancellationExitBehaviourTests
{
    [Test]
    public async Task GracefulExit_CallerCancellation_SendsInterruptAndExits()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-requested-graceful-{Guid.NewGuid():N}.marker");
        string readyPath = $"{markerPath}.ready";

        using ProcessWrapper process = ProcessTestHelper.CreateSignalTrappingProcess(markerPath, sleepSeconds: 30);
        using CancellationTokenSource cancellationTokenSource = new();

        ProcessExitConfiguration exitConfiguration = new(
            ProcessTimeoutPolicy.FromTimeSpan(TimeSpan.FromSeconds(30)),
            ProcessExitBehaviour.GracefulExit,
            cancellationThrowsException: false);

        process.Start();

        try
        {
            // The helper arms its signal handlers during CLR startup. Deliver the interrupt
            // only once it reports readiness, so the marker proves the handler ran.
            if (!OperatingSystem.IsWindows())
            {
                await ProcessTestHelper.WaitForConditionAsync(
                        () => File.Exists(readyPath), TimeSpan.FromSeconds(10),
                        failureMessage: "The signal-trapping helper did not become ready.")
                    .ConfigureAwait(true);
            }

            Task waitTask = process.WaitForExitOrTimeoutAsync(exitConfiguration, cancellationTokenSource.Token);
            await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

            // On Unix the helper receives SIGTERM and exits at once. On Windows the test host
            // cannot attach to the helper's console, so the 11 second grace period ends with a
            // forceful kill.
            await waitTask.WaitAsync(TimeSpan.FromSeconds(25)).ConfigureAwait(true);

            await Assert.That(process.HasExited).IsTrue();
            await Assert.That(process.Canceled).IsTrue();

            // The Unix helper writes the marker when it receives SIGTERM.
            if (!OperatingSystem.IsWindows())
            {
                await ProcessTestHelper.WaitForConditionAsync(
                        () => File.Exists(markerPath), TimeSpan.FromSeconds(10),
                        failureMessage: "The child did not write the interrupt marker.")
                    .ConfigureAwait(true);
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(true); } catch { process.Kill(); }
            }

            if (File.Exists(markerPath))
                File.Delete(markerPath);
            if (File.Exists(readyPath))
                File.Delete(readyPath);
        }
    }

    [Test]
    public async Task WaitForExit_CallerCancellation_LeavesLongLivedChildRunning()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-requested-waitforexit-{Guid.NewGuid():N}.marker");

        using ProcessWrapper process = ProcessTestHelper.CreateSignalTrappingProcess(markerPath, sleepSeconds: 30);
        using CancellationTokenSource cancellationTokenSource = new();

        ProcessExitConfiguration exitConfiguration = new(
            new ProcessTimeoutPolicy(TimeSpan.FromSeconds(30), enabled: false),
            ProcessExitBehaviour.WaitForExit,
            cancellationThrowsException: false);

        process.Start();
        Task waitTask = process.WaitForExitOrTimeoutAsync(exitConfiguration, cancellationTokenSource.Token);

        try
        {
            await cancellationTokenSource.CancelAsync().ConfigureAwait(true);
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(true);

            await Assert.That(waitTask.IsCompleted).IsFalse();
            await Assert.That(process.HasExited).IsFalse();
            await Assert.That(process.Canceled).IsTrue();
        }
        finally
        {
            // The test owns the child. Kill it here so the pending wait can finish.
            process.ForcefulExit();
            await waitTask.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

            if (File.Exists(markerPath))
                File.Delete(markerPath);
        }
    }
}
