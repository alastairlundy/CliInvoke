/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Core.Exceptions;
using CliInvoke.Processes;

using TUnit.Core.Exceptions;

// MA0032 ("use an overload with a CancellationToken argument") suggests passing a token to
// Task.WaitAsync here. Suppressed deliberately: in these tests the caller's token has already
// been cancelled when WaitAsync is called, so passing it would make WaitAsync throw
// TaskCanceledException immediately instead of awaiting the task that absorbs cancellation into
// result.Canceled == true — which is exactly the contract these tests verify.
#pragma warning disable MA0032

namespace CliInvoke.Tests.Invokers.Cancellation;

/// <summary>
///     Contract tests for buffered-mode cancellation: when
///     <c>CancellationThrowsException</c> is false (the default), a cancelled buffered run
///     returns a normal <see cref="BufferedProcessResult"/> with <c>Canceled</c> set instead
///     of throwing an <see cref="OperationCanceledException"/>; when it is true, the OCE
///     propagates. A cancelled run keeps output that completed before cancellation, and a
///     drain cancelled with the run contributes no output. Raw mode is a regression guard.
/// </summary>
public class BufferedCancellationContractTests
{
    /// <summary>
    ///     Buffered mode with the default exit configuration
    ///     (<c>CancellationThrowsException = false</c>): cancelling the caller's token
    ///     mid-run must complete normally with <c>Canceled</c> set instead of throwing an
    ///     <see cref="OperationCanceledException"/>. The helper writes no output and its
    ///     drain is cancelled with the run, so the captured output is empty.
    /// </summary>
    [Test]
    public async Task Buffered_CallerCancellation_DefaultExitConfiguration_ReturnsCanceledResultWithoutThrowing()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-buffered-cancel-default-{Guid.NewGuid():N}.marker");

        using CancellationTokenSource cancellationTokenSource = new();

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 10", outputRedirection: true);

        ProcessExitConfiguration exitConfiguration = new(
            new ProcessTimeoutPolicy(TimeSpan.FromSeconds(30), enabled: true),
            cancellationThrowsException: false);

        ExternalProcess process = new(new FilePathResolver(), configuration, exitConfiguration);

        try
        {
            process.Start();

            // The capture runs synchronously up to its first pending await, so by the
            // time this call returns the wait and drain tasks are armed on the child
            // and the cancellation below deterministically cancels them.
            Task<BufferedProcessResult> captureTask =
                process.CaptureBufferedResultAsync(cancellationTokenSource.Token);
            await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

            BufferedProcessResult result =
                await captureTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);

            await Assert.That(result.Canceled).IsTrue();
            await Assert.That(result.StandardOutput).IsEqualTo(string.Empty);
            await Assert.That(result.StandardError).IsEqualTo(string.Empty);
        }
        finally
        {
            if (!process.HasExited)
            {
                await process.Kill().ConfigureAwait(true);
                // Kill returns promptly after requesting termination. Wait explicitly
                // before disposing and removing the helper's marker file.
                await process.WaitForExitOrTimeoutAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            process.Dispose();

            if (File.Exists(markerPath))
                File.Delete(markerPath);
        }
    }

    /// <summary>
    ///     A cancelled buffered run keeps output that finished before cancellation. The
    ///     child writes its line and closes stdout, so the drain completes while the wait
    ///     is still pending. Cancelling the caller's token afterwards must return that
    ///     completed text with <c>Canceled</c> set, not discard it.
    /// </summary>
    [Test]
    public async Task Buffered_CancellationAfterDrainCompletes_PreservesCapturedOutput()
    {
        (string targetFilePath, string arguments) = GetWriteThenSleepCommand();

        ProcessConfiguration configuration = new(targetFilePath, arguments, outputRedirection: true);
        ProcessExitConfiguration exitConfiguration = new(
            ProcessTimeoutPolicy.None,
            ProcessExitBehaviour.ForcefulExit,
            ProcessExceptionBehaviour.SuppressExceptions,
            cancellationThrowsException: false);

        using CancellationTokenSource cancellationTokenSource = new();
        cancellationTokenSource.CancelAfter(TimeSpan.FromSeconds(5));

        ExternalProcess process = new(new FilePathResolver(), configuration, exitConfiguration);

        try
        {
            process.Start();

            BufferedProcessResult result = await process
                .CaptureBufferedResultAsync(cancellationTokenSource.Token)
                .WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(true);

            await Assert.That(result.Canceled).IsTrue();
            await Assert.That(result.StandardOutput).IsEqualTo("completed-output");
        }
        finally
        {
            if (!process.HasExited)
            {
                await process.Kill().ConfigureAwait(true);
                // Kill returns promptly after requesting termination. Wait explicitly
                // before disposing.
                await process.WaitForExitOrTimeoutAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            process.Dispose();
        }
    }

    /// <summary>
    ///     Buffered mode with <c>CancellationThrowsException = true</c>: the same caller
    ///     cancellation must propagate an <see cref="OperationCanceledException"/> to the
    ///     caller instead of being absorbed into a result.
    /// </summary>
    [Test]
    public async Task Buffered_CallerCancellation_WithCancellationThrowsException_PropagatesOperationCanceled()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-buffered-cancel-throws-{Guid.NewGuid():N}.marker");

        using CancellationTokenSource cancellationTokenSource = new();

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 10", outputRedirection: true);

        ProcessExitConfiguration exitConfiguration = new(
            new ProcessTimeoutPolicy(TimeSpan.FromSeconds(30), enabled: true),
            cancellationThrowsException: true);

        ExternalProcess process = new(new FilePathResolver(), configuration, exitConfiguration);

        try
        {
            process.Start();

            Task<BufferedProcessResult> captureTask =
                process.CaptureBufferedResultAsync(cancellationTokenSource.Token);
            await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

            OperationCanceledException? propagated = null;
            try
            {
                await captureTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
            }
            catch (OperationCanceledException exception)
            {
                propagated = exception;
            }

            await Assert.That(propagated).IsNotNull();
        }
        finally
        {
            if (!process.HasExited)
            {
                await process.Kill().ConfigureAwait(true);
                // Kill returns promptly after requesting termination. Wait explicitly
                // before disposing and removing the helper's marker file.
                await process.WaitForExitOrTimeoutAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            process.Dispose();

            if (File.Exists(markerPath))
                File.Delete(markerPath);
        }
    }

    /// <summary>
    ///     Buffered mode with <c>CancellationThrowsException = true</c> and a forceful timer
    ///     timeout: the kill timer's cancellation must propagate an
    ///     <see cref="OperationCanceledException"/> to the caller — surfaced as the concrete
    ///     <see cref="CliInvokeTimeoutException"/> — so existing OCE handlers around the
    ///     buffered APIs keep catching timer-driven timeouts, not just caller cancellations.
    /// </summary>
    [Test]
    public async Task Buffered_TimerTimeout_WithCancellationThrowsException_PropagatesOperationCanceled()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-buffered-timeout-throws-{Guid.NewGuid():N}.marker");

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 30", outputRedirection: true);

        ProcessExitConfiguration exitConfiguration = new(
            ProcessTimeoutPolicy.FromTimeSpan(TimeSpan.FromSeconds(2), ProcessExitBehaviour.ForcefulExit),
            cancellationThrowsException: true);

        ExternalProcess process = new(new FilePathResolver(), configuration, exitConfiguration);

        try
        {
            process.Start();

            Task<BufferedProcessResult> captureTask =
                process.CaptureBufferedResultAsync(CancellationToken.None);

            OperationCanceledException? propagated = null;
            try
            {
                await captureTask.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(true);
            }
            catch (OperationCanceledException exception)
            {
                propagated = exception;
            }

            await Assert.That(propagated).IsNotNull();
            await Assert.That(propagated).IsTypeOf<CliInvokeTimeoutException>();
        }
        finally
        {
            if (!process.HasExited)
            {
                await process.Kill().ConfigureAwait(true);
                // Kill returns promptly after requesting termination. Wait explicitly
                // before disposing and removing the helper's marker file.
                await process.WaitForExitOrTimeoutAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            process.Dispose();

            if (File.Exists(markerPath))
                File.Delete(markerPath);
        }
    }

    /// <summary>
    ///     Regression guard for the already-correct raw-mode path: cancelling the caller's
    ///     token mid-run returns a normal <see cref="ProcessResult"/> with <c>Canceled</c>
    ///     set instead of throwing.
    /// </summary>
    [Test]
    public async Task Raw_CallerCancellation_DefaultExitConfiguration_ReturnsCanceledResult()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-raw-cancel-default-{Guid.NewGuid():N}.marker");

        using CancellationTokenSource cancellationTokenSource = new();

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 10", outputRedirection: false);

        ProcessExitConfiguration exitConfiguration = new(
            new ProcessTimeoutPolicy(TimeSpan.FromSeconds(30), enabled: true),
            cancellationThrowsException: false);

        ExternalProcess process = new(new FilePathResolver(), configuration, exitConfiguration);

        try
        {
            process.Start();

            Task<ProcessResult> waitTask =
                process.WaitForExitOrTimeoutAsync(cancellationTokenSource.Token);
            await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

            ProcessResult result = await waitTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);

            await Assert.That(result.Canceled).IsTrue();
        }
        finally
        {
            if (!process.HasExited)
            {
                await process.Kill().ConfigureAwait(true);
                // Kill returns promptly after requesting termination. Wait explicitly
                // before disposing and removing the helper's marker file.
                await process.WaitForExitOrTimeoutAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            process.Dispose();

            if (File.Exists(markerPath))
                File.Delete(markerPath);
        }
    }

    /// <summary>
    ///     Returns a child that writes one line, closes its stdout pipe, then sleeps.
    ///     Closing stdout completes the output drain before cancellation, so the test can
    ///     check that completed output survives a cancelled run. The compiled helper is
    ///     used on every platform: closing <c>Console.Out</c> in a plain .NET child
    ///     releases the pipe write handle, while a PowerShell host keeps its own stdout
    ///     writer open and never signals end-of-file.
    /// </summary>
    private static (string TargetFilePath, string Arguments) GetWriteThenSleepCommand()
    {
        string helperPath = ProcessTestHelper.GetSignalTrappingHelperPath();
        return (helperPath, "write-close-sleep completed-output 30");
    }
}
