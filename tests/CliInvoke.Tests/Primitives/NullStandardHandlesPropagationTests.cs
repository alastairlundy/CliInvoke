/*
    CliInvoke.Tests
    Copyright (C) 2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#if NET11_0
using CliInvoke.Core.Factories;
using CliInvoke.Core.Middleware;
using CliInvoke.Extensions;
using CliInvoke.Extensibility;
using CliInvoke.Internal;
using CliInvoke.Specializations;
using Microsoft.Extensions.DependencyInjection;

namespace CliInvoke.Tests.Primitives;

/// <summary>
///     Proves the net11.0 null-handle flag survives configuration rewrite seams:
///     builder, derivation hook, shell rewriter, and runner factory.
/// </summary>
public class NullStandardHandlesPropagationTests
{
    private static ProcessConfiguration NullHandleTarget() => new()
    {
        TargetFilePath = "whoami.exe",
        NullStandardHandles = true,
    };

    [Test]
    public async Task Builder_SourceSeed_PreservesNullStandardHandles()
    {
        ProcessConfiguration source = NullHandleTarget();

        using ProcessConfigurationBuilder builder = new(source);

        ProcessConfiguration built = builder.Build();

        await Assert.That(built.NullStandardHandles).IsTrue();
    }

    [Test]
    public async Task Builder_SetNullStandardHandles_Build_PreservesFlag()
    {
        using ProcessConfigurationBuilder builder = new("whoami.exe");

        ProcessConfiguration built = builder
            .SetNullStandardHandles(true)
            .Build();

        await Assert.That(built.NullStandardHandles).IsTrue();
        await Assert.That(built.OutputRedirection).IsFalse();
    }

    [Test]
    public async Task Builder_SetNullStandardHandles_WithShellExecution_BuildThrows()
    {
        // Builder setters do not validate; the contradiction surfaces at Build time.
        await Assert.That(() =>
        {
            using ProcessConfigurationBuilder builder = new("whoami.exe");
            builder.SetNullStandardHandles(true).UseShellExecution(true).Build();
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task Builder_SetNullStandardHandles_WithOutputRedirection_BuildThrows()
    {
        // Builder setters do not validate; the contradiction surfaces at Build time.
        await Assert.That(() =>
        {
            using ProcessConfigurationBuilder builder = new("whoami.exe");
            builder.SetNullStandardHandles(true).SetOutputRedirection(true).Build();
        }).Throws<ArgumentException>();
    }

    [Test]
    public async Task Derive_EmptyDelta_PreservesNullStandardHandles()
    {
        ProcessConfiguration source = NullHandleTarget();

        ProcessConfiguration derived = ProcessConfigurationDerivation.Derive(
            source, _ => { });

        await Assert.That(derived.NullStandardHandles).IsTrue();
    }

    [Test]
    public async Task ShellRewriter_PowerShell_PreservesNullStandardHandles()
    {
        ProcessConfiguration rewritten = ShellRewriter.Rewrite(
            NullHandleTarget(),
            shellTargetPath: "pwsh.exe",
            runnerArgs: "-NoProfile -NonInteractive -Command",
            kind: ShellKind.PowerShell,
            windowCreation: false,
            useShellExecution: false);

        await Assert.That(rewritten.NullStandardHandles).IsTrue();
        await Assert.That(rewritten.OutputRedirection).IsFalse();
    }

    [Test]
    public async Task ShellRewriter_Cmd_PreservesNullStandardHandles()
    {
        ProcessConfiguration rewritten = ShellRewriter.Rewrite(
            NullHandleTarget(),
            shellTargetPath: "cmd.exe",
            runnerArgs: "/c",
            kind: ShellKind.Cmd,
            windowCreation: false,
            useShellExecution: false);

        await Assert.That(rewritten.NullStandardHandles).IsTrue();
        await Assert.That(rewritten.OutputRedirection).IsFalse();
    }

    [Test]
    public async Task ShellRewriter_Posix_PreservesNullStandardHandles()
    {
        ProcessConfiguration rewritten = ShellRewriter.Rewrite(
            NullHandleTarget(),
            shellTargetPath: "sh",
            runnerArgs: "-c",
            kind: ShellKind.Posix,
            windowCreation: false,
            useShellExecution: false);

        await Assert.That(rewritten.NullStandardHandles).IsTrue();
        await Assert.That(rewritten.OutputRedirection).IsFalse();
    }

    [Test]
    public async Task RunnerConfigurationFactory_NonShellRunner_PropagatesNullStandardHandles()
    {
        ProcessConfiguration target = NullHandleTarget();
        ProcessConfiguration runner = new() { TargetFilePath = "sudo" };

        ProcessConfiguration result = new RunnerConfigurationFactory()
            .CreateRunnerConfiguration(target, runner);

        await Assert.That(result.NullStandardHandles).IsTrue();
        await Assert.That(result.OutputRedirection).IsFalse();
    }

    [Test]
    public async Task RunnerConfigurationFactory_PowerShellRunner_PropagatesNullStandardHandles()
    {
        ProcessConfiguration target = NullHandleTarget();
        ProcessConfiguration runner = new() { TargetFilePath = "pwsh" };

        ProcessConfiguration result = new RunnerConfigurationFactory()
            .CreateRunnerConfiguration(target, runner);

        await Assert.That(result.NullStandardHandles).IsTrue();
        await Assert.That(result.OutputRedirection).IsFalse();
    }

    /// <summary>
    ///     Runs a null-handle configuration through real PowerShell middleware whose
    ///     terminal stage is a stub factory, and returns the configuration it received.
    /// </summary>
    private static async Task<ProcessConfiguration> RunThroughUsePowerShellAsync(
        ProcessConfiguration configuration)
    {
        IServiceCollection services = new ServiceCollection();

        CountingExternalProcessFactory factory = new CountingExternalProcessFactory();
        services.AddSingleton<IExternalProcessFactory>(factory);

        services.AddCliInvokeSpecializations();
        services.AddCliInvoke(builder => builder.UsePowerShell());

        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker invoker = scope.ServiceProvider.GetRequiredService<IProcessInvoker>();

        await invoker.ExecuteAsync(configuration).ConfigureAwait(true);

        await Assert.That(factory.LastConfiguration).IsNotNull();
        return factory.LastConfiguration!;
    }

    [Test]
    public async Task UsePowerShellMiddleware_PreservesNullStandardHandles()
    {
        ProcessConfiguration wrapped = await RunThroughUsePowerShellAsync(
            NullHandleTarget()).ConfigureAwait(true);

        await Assert.That(wrapped.NullStandardHandles).IsTrue();
        await Assert.That(wrapped.OutputRedirection).IsFalse();
    }

    [Test]
    public async Task UsePowerShellMiddleware_NullHandlesWithBufferedMode_Throws()
    {
        // Buffered mode forces output redirection, which contradicts null handles.
        await Assert.That(async () =>
        {
            await RunThroughUsePowerShellBufferedAsync(NullHandleTarget())
                .ConfigureAwait(true);
        }).Throws<ArgumentException>();
    }

    private static async Task<BufferedProcessResult> RunThroughUsePowerShellBufferedAsync(
        ProcessConfiguration configuration)
    {
        IServiceCollection services = new ServiceCollection();

        CountingExternalProcessFactory factory = new CountingExternalProcessFactory();
        services.AddSingleton<IExternalProcessFactory>(factory);

        services.AddCliInvokeSpecializations();
        services.AddCliInvoke(builder => builder.UsePowerShell());

        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker invoker = scope.ServiceProvider.GetRequiredService<IProcessInvoker>();

        return await invoker.ExecuteBufferedAsync(configuration,
            ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);
    }

    [Test]
    public async Task NullStandardHandles_ParticipatesInEquality()
    {
        ProcessConfiguration baseline = new() { TargetFilePath = "foo.exe" };
        ProcessConfiguration nulled = new()
        {
            TargetFilePath = "foo.exe",
            NullStandardHandles = true,
        };
        ProcessConfiguration nulledCopy = new()
        {
            TargetFilePath = "foo.exe",
            NullStandardHandles = true,
        };

        await Assert.That(baseline.Equals(nulled)).IsFalse();
        await Assert.That(baseline.GetHashCode()).IsNotEqualTo(nulled.GetHashCode());

        await Assert.That(nulled.Equals(nulledCopy)).IsTrue();
        await Assert.That(nulled.GetHashCode()).IsEqualTo(nulledCopy.GetHashCode());
    }
}
#endif
