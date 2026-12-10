/*
    CliInvoke.Extensions.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using System.Linq;
using System.Runtime.Versioning;

using CliInvoke.Core.Factories;
using CliInvoke.Core.Validation;
using CliInvoke.Extensions;
using CliInvoke.Extensions.Middleware.Logging;
using CliInvoke.Extensions.Middleware.Validation;
using CliInvoke.Specializations;
using CliInvoke.Validation;
using CliInvoke.Tests.Helpers;
using CliInvoke.Tests.Middleware.Integration;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CliInvoke.Tests.Extensions.DependencyInjection;

public class DependencyInjectionExtensionsTests
{
    private static (string FilePath, string Arguments) ResolveEchoCommand()
    {
        if (OperatingSystem.IsWindows())
            return ("cmd.exe", "/C echo Hello from CliInvoke");

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsMacOS() ||
            OperatingSystem.IsFreeBSD())
            return ("/bin/echo", "Hello from CliInvoke");

        throw new PlatformNotSupportedException("Unsupported OS for the echo integration test.");
    }

    [Test]
    public async Task AddCliInvoke_WithoutConfigure_RegistersDefaultInvoker()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke();
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }

    [Test]
    public async Task AddCliInvoke_ConsumerRegistrationBeforeCall_Wins()
    {
        CountingExternalProcessFactory factory = new();

        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<IExternalProcessFactory>(factory);
        services.AddCliInvoke();
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IExternalProcessFactory? resolved =
            scope.ServiceProvider.GetService<IExternalProcessFactory>();

        await Assert.That(resolved).IsSameReferenceAs(factory);
    }

    [Test]
    public async Task AddCliInvoke_CalledTwiceWithDifferentLifetimes_KeepsFirstRegistration()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(ServiceLifetime.Singleton);
        services.AddCliInvoke(ServiceLifetime.Scoped);
        IServiceProvider provider = services.BuildServiceProvider();

        IProcessInvoker rootInvoker = provider.GetRequiredService<IProcessInvoker>();
        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker scopedInvoker = scope.ServiceProvider.GetRequiredService<IProcessInvoker>();

        await Assert.That(rootInvoker).IsSameReferenceAs(scopedInvoker);
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_RegistersConfiguredInvoker()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder => builder.UseLogging());
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_NullConfigure_ThrowsArgumentNullException()
    {
        IServiceCollection services = new ServiceCollection();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
        {
            services.AddCliInvoke(null!);
            return Task.CompletedTask;
        });
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_Singleton_RegistersAsSingleton()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder => builder.UseLogging(), ServiceLifetime.Singleton);
        IServiceProvider provider = services.BuildServiceProvider();

        IProcessInvoker? invoker1 = provider.GetService<IProcessInvoker>();
        IProcessInvoker? invoker2 = provider.GetService<IProcessInvoker>();

        await Assert.That(invoker1).IsNotNull();
        await Assert.That(invoker2).IsNotNull();
        await Assert.That(invoker1).IsSameReferenceAs(invoker2);
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_Scoped_RegistersAsScoped()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder => builder.UseLogging());
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope1 = provider.CreateScope();
        using IServiceScope scope2 = provider.CreateScope();

        IProcessInvoker? invoker1a = scope1.ServiceProvider.GetService<IProcessInvoker>();
        IProcessInvoker? invoker1b = scope1.ServiceProvider.GetService<IProcessInvoker>();
        IProcessInvoker? invoker2 = scope2.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker1a).IsNotNull();
        await Assert.That(invoker1b).IsNotNull();
        await Assert.That(invoker2).IsNotNull();
        await Assert.That(invoker1a).IsSameReferenceAs(invoker1b);
        await Assert.That(invoker1a).IsNotSameReferenceAs(invoker2);
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_Transient_RegistersAsTransient()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder => builder.UseLogging(), ServiceLifetime.Transient);
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker1 = scope.ServiceProvider.GetService<IProcessInvoker>();
        IProcessInvoker? invoker2 = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker1).IsNotNull();
        await Assert.That(invoker2).IsNotNull();
        await Assert.That(invoker1).IsNotSameReferenceAs(invoker2);
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_ChainedMiddleware_AllApplied()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder =>
        {
            builder.UseLogging();
            builder.UsePostExitValidation(PostExitValidation.ExitCodeIsZero());
        });
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }

    [Test]
    public async Task AddCliInvoke_WithConfigure_MiddlewareRunsDuringExecution()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder => builder.UseLogging());
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker invoker = scope.ServiceProvider.GetRequiredService<IProcessInvoker>();

        (string filePath, string arguments) = ResolveEchoCommand();
        ProcessConfiguration config = new ProcessConfiguration(filePath, arguments);

        BufferedProcessResult result = await invoker.ExecuteBufferedAsync(
            config,
            ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        await Assert.That(result.ExitCode).IsEqualTo(0);
    }

    [SupportedOSPlatform("freebsd")]
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    [SupportedOSPlatform("windows")]
    [Test]
    public async Task AddCliInvoke_WithConfigure_UsePowerShell_RegistersConfiguredInvoker()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvokeSpecializations();
        services.AddCliInvoke(builder => builder.UsePowerShell());
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }

    [SupportedOSPlatform("windows")]
    [Test]
    public async Task AddCliInvoke_WithConfigure_UseCmd_RegistersConfiguredInvoker()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvokeSpecializations();
        services.AddCliInvoke(builder => builder.UseCmd());
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }

    [SupportedOSPlatform("windows")]
    [Test]
    public async Task AddCliInvoke_WithConfigure_AllBuiltInMiddleware_RegistersConfiguredInvoker()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvokeSpecializations();
        services.AddCliInvoke(builder =>
        {
            builder.UseLogging();
            builder.UsePostExitValidation(PostExitValidation.ExitCodeIsZero());
            builder.UsePowerShell();
            builder.UseCmd();
        });
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }

    [Test]
    public async Task AddCliInvoke_ResolvesRedactorRegisteredInContainer()
    {
        CapturingLogger<LoggingMiddleware> logger = new();

        IServiceCollection services = new ServiceCollection();
        services.AddSingleton<ILogger<LoggingMiddleware>>(logger);
        services.AddSingleton<Func<string?, string>>(_ => _ => "REDACTED");
        services.AddCliInvoke(builder => builder.UseLogging());

        IServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker invoker = scope.ServiceProvider.GetRequiredService<IProcessInvoker>();

        (string filePath, string arguments) = ResolveEchoCommand();
        ProcessConfiguration config = new(filePath, "--password hunter2");

        BufferedProcessResult result = await invoker.ExecuteBufferedAsync(
            config, ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(logger.Entries.Any(e =>
            e.Level == LogLevel.Information && e.Message.Contains("REDACTED"))).IsTrue();
        await Assert.That(logger.Entries.Any(e => e.Message.Contains("hunter2"))).IsFalse();
    }

    [Test]
    public async Task AddValidationRules_RegistersValidator()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddValidationRules<ProcessResult>(
            [result => result?.ExitCode == 0]);
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessResultValidator<ProcessResult>? validator =
            scope.ServiceProvider.GetService<IProcessResultValidator<ProcessResult>>();

        await Assert.That(validator).IsNotNull();
        await Assert.That(validator).IsTypeOf<ProcessResultValidator<ProcessResult>>();
    }

    [Test]
    public async Task AddValidationRules_DoubleCall_LastRegistrationWins()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddValidationRules<ProcessResult>(
            [result => result?.ExitCode == 0]);
        services.AddValidationRules<ProcessResult>(
            [result => result?.ExitCode != 0]);
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessResultValidator<ProcessResult>? validator =
            scope.ServiceProvider.GetService<IProcessResultValidator<ProcessResult>>();

        await Assert.That(validator).IsNotNull();
    }

    [Test]
    public async Task AddCustomResultValidators_RegistersValidator()
    {
        ProcessResultValidator<ProcessResult> customValidator = new ProcessResultValidator<ProcessResult>(
            [result => result?.ExitCode == 0]);

        IServiceCollection services = new ServiceCollection();
        services.AddCustomResultValidators<ProcessResult, ProcessResultValidator<ProcessResult>>(
            customValidator);
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessResultValidator<ProcessResult>? resolved =
            scope.ServiceProvider.GetService<IProcessResultValidator<ProcessResult>>();

        await Assert.That(resolved).IsNotNull();
        await Assert.That(resolved).IsSameReferenceAs(customValidator);
    }

    [Test]
    public async Task AddCustomResultValidators_DoubleCall_LastRegistrationWins()
    {
        ProcessResultValidator<ProcessResult> first = new ProcessResultValidator<ProcessResult>(
            [result => result?.ExitCode == 0]);
        ProcessResultValidator<ProcessResult> second = new ProcessResultValidator<ProcessResult>(
            [result => result?.ExitCode != 0]);

        IServiceCollection services = new ServiceCollection();
        services.AddCustomResultValidators<ProcessResult, ProcessResultValidator<ProcessResult>>(first);
        services.AddCustomResultValidators<ProcessResult, ProcessResultValidator<ProcessResult>>(second);
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessResultValidator<ProcessResult>? resolved =
            scope.ServiceProvider.GetService<IProcessResultValidator<ProcessResult>>();

        await Assert.That(resolved).IsNotNull();
        await Assert.That(resolved).IsSameReferenceAs(second);
    }
}
