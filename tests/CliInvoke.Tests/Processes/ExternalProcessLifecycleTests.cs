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
///     Tests the post-dispose lifecycle guards and subscriber-fault handling on
///     <see cref="ExternalProcess"/>.
/// </summary>
public class ExternalProcessLifecycleTests
{
    [Test]
    public async Task Start_AfterDispose_ThrowsObjectDisposedException()
    {
        ProcessConfiguration configuration = new(ProcessTestHelper.GetTargetFilePath(),
            ProcessTestHelper.GetExitingArguments(), outputRedirection: false);

        ExternalProcess process = new(new FilePathResolver(), configuration);
        process.Dispose();

        await Assert.That(() => process.Start()).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task StartAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        ProcessConfiguration configuration = new(ProcessTestHelper.GetTargetFilePath(),
            ProcessTestHelper.GetExitingArguments(), outputRedirection: false);

        ExternalProcess process = new(new FilePathResolver(), configuration);
        process.Dispose();

        await Assert.That(async () => await process.StartAsync(CancellationToken.None)
            .ConfigureAwait(true)).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task StartAsync_WithConfiguration_AfterDispose_ThrowsObjectDisposedException()
    {
        ProcessConfiguration configuration = new(ProcessTestHelper.GetTargetFilePath(),
            ProcessTestHelper.GetExitingArguments(), outputRedirection: false);

        ExternalProcess process = new(new FilePathResolver(), configuration);
        process.Dispose();

        await Assert.That(async () => await process
                .StartAsync(configuration, CancellationToken.None).ConfigureAwait(true))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task Kill_AfterDispose_ThrowsObjectDisposedException()
    {
        ProcessConfiguration configuration = new(ProcessTestHelper.GetTargetFilePath(),
            ProcessTestHelper.GetExitingArguments(), outputRedirection: false);

        ExternalProcess process = new(new FilePathResolver(), configuration);
        process.Dispose();

        await Assert.That(() => process.Kill()).Throws<ObjectDisposedException>();
    }

    /// <summary>
    ///     A faulting <see cref="ExternalProcess.Started"/> subscriber must not leave the
    ///     already-started child running. The exception reaches the Start caller only after
    ///     the child is terminated.
    /// </summary>
    [Test]
    public async Task StartedSubscriberThrows_TerminatesChildAndPropagates()
    {
        string markerPath = Path.Combine(Path.GetTempPath(),
            $"cliinvoke-started-subscriber-{Guid.NewGuid():N}.marker");

        ProcessConfiguration configuration = new(
            ProcessTestHelper.GetSignalTrappingHelperPath(),
            $"\"{markerPath}\" 30", outputRedirection: false);

        using ExternalProcess process = new(new FilePathResolver(), configuration);
        process.Started += (_, _) =>
            throw new FormatException("Started subscriber fault.");

        await Assert.That(() => process.Start()).Throws<FormatException>();

        await ProcessTestHelper.WaitForConditionAsync(
                () => process.HasExited,
                TimeSpan.FromSeconds(10),
                failureMessage:
                "The started child was still running after a Started subscriber threw.")
            .ConfigureAwait(true);

        if (File.Exists(markerPath))
            File.Delete(markerPath);
    }

    /// <summary>
    ///     An exception thrown by an <see cref="ExternalProcess.Exited"/> subscriber is absorbed
    ///     in the BCL's thread-pool callback. The wait still returns a normal result.
    /// </summary>
    [Test]
    public async Task ExitedSubscriberThrows_IsAbsorbed()
    {
        ProcessConfiguration configuration = new(ProcessTestHelper.GetTargetFilePath(),
            ProcessTestHelper.GetExitingArguments(), outputRedirection: false);

        using ExternalProcess process = new(new FilePathResolver(), configuration);
        process.Exited += (_, _) =>
            throw new InvalidOperationException("Exited subscriber fault.");

        process.Start();

        ProcessResult result = await process.WaitForExitOrTimeoutAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);

        await Assert.That(result.Canceled).IsFalse();
    }
}
