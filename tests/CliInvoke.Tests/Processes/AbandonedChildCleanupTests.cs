/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using CliInvoke.Processes;

namespace CliInvoke.Tests.Processes;

/// <summary>
///     Pins the abandoned-invocation cleanup for a token cancelled before the wait began.
///     Such a token resolves as a caller cancellation under the exit configuration: with
///     the result contract the call returns <c>Canceled</c> instead of throwing, and a
///     started child is still terminated. Each child here would otherwise sleep for 30
///     seconds, and a guard fails with a stated reason if the child keeps running.
/// </summary>
public class AbandonedChildCleanupTests
{
    /// <summary>
    ///     Buffered mode: the capture rejects a pre-cancelled token before arming the kill
    ///     machinery, so the started child must still be terminated before a canceled result
    ///     is returned.
    /// </summary>
    [Test]
    public async Task CaptureBufferedResultAsync_PreCancelledToken_TerminatesStartedChild()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-abandoned-buffered-{Guid.NewGuid():N}.marker");

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 30", outputRedirection: true);

        using CancellationTokenSource cancellationTokenSource = new();
        await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

        using ExternalProcess process = new(new FilePathResolver(), configuration, CreateForcefulResultConfig());

        process.Start();

        BufferedProcessResult result = await process
            .CaptureBufferedResultAsync(cancellationTokenSource.Token).ConfigureAwait(true);

        await Assert.That(result.Canceled).IsTrue();

        await ProcessTestHelper.WaitForConditionAsync(
                () => process.HasExited,
                TimeSpan.FromSeconds(10),
                failureMessage:
                "The started child was still running after a pre-canceled buffered invocation returned.")
            .ConfigureAwait(true);

        if (File.Exists(markerPath))
            File.Delete(markerPath);
    }

    /// <summary>
    ///     Raw mode: the wait rejects a pre-cancelled token at the same point the
    ///     cancellation machinery would have been armed, so the started child must still
    ///     be terminated before a canceled result is returned.
    /// </summary>
    [Test]
    public async Task WaitForExitOrTimeoutAsync_PreCancelledToken_TerminatesStartedChild()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-abandoned-raw-{Guid.NewGuid():N}.marker");

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 30", outputRedirection: true);

        using CancellationTokenSource cancellationTokenSource = new();
        await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

        using ExternalProcess process = new(new FilePathResolver(), configuration, CreateForcefulResultConfig());

        process.Start();

        ProcessResult result = await process
            .WaitForExitOrTimeoutAsync(cancellationTokenSource.Token).ConfigureAwait(true);

        await Assert.That(result.Canceled).IsTrue();

        await ProcessTestHelper.WaitForConditionAsync(
                () => process.HasExited,
                TimeSpan.FromSeconds(10),
                failureMessage:
                "The started child was still running after a pre-canceled raw wait returned.")
            .ConfigureAwait(true);

        if (File.Exists(markerPath))
            File.Delete(markerPath);
    }

    /// <summary>
    ///     A pre-cancelled token with <c>CancellationThrowsException = false</c> produces a
    ///     canceled result rather than throwing. The child exits immediately, so no kill
    ///     timing is involved and the assertion pins only the exit-configuration contract.
    /// </summary>
    [Test]
    public async Task PreCancelledToken_WithResultContract_ReturnsCanceledResult()
    {
        (string targetFilePath, string arguments) = ProcessTestHelper.GetQuietChildCommand();
        ProcessConfiguration configuration = new(targetFilePath, arguments, outputRedirection: true);

        using CancellationTokenSource cancellationTokenSource = new();
        await cancellationTokenSource.CancelAsync().ConfigureAwait(true);

        using ExternalProcess process = new(new FilePathResolver(), configuration,
            ProcessExitConfiguration.CreateGraceful());

        BufferedProcessResult result = await process
            .CaptureBufferedResultAsync(cancellationTokenSource.Token)
            .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        await Assert.That(result.Canceled).IsTrue();
    }

    /// <summary>
    ///     Creates a result-returning configuration that kills a started child at once, so
    ///     the cleanup guard does not depend on the graceful interrupt's wait period.
    /// </summary>
    private static ProcessExitConfiguration CreateForcefulResultConfig()
        => ProcessExitConfiguration.Create(ProcessTimeoutPolicy.None,
            ProcessExitBehaviour.ForcefulExit, suppressExceptions: true);
}
