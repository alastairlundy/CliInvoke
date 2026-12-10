/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Builders;
using CliInvoke.Core.Validation;
using CliInvoke.Extensibility;
using CliInvoke.Extensions.Middleware.Retry;
using CliInvoke.Factories;
using CliInvoke.Validation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using LoggingMiddleware = CliInvoke.Extensions.Middleware.Logging.LoggingMiddleware;

// ReSharper disable once CheckNamespace
namespace CliInvoke.Extensions;

/// <summary>
///     Provides extension methods for setting up dependency injection for CliInvoke's core
///     services and built-in middleware.
/// </summary>
/// <remarks>
///     <para>
///         These methods register CliInvoke's core services and CliInvoke's core built-in
///         middleware (<c>LoggingMiddleware</c>, <c>RetryMiddleware</c>). The registered
///         <c>IProcessConfigurationBuilder</c> resolves to a blank builder with an empty
///         target path: the only public constructor takes the target file path, which the
///         container cannot supply, so callers set the target via <c>SetTargetFilePath</c>
///         before building.
///     </para>
///     <para>
///         Platform middleware shipped in the CliInvoke.Specializations package
///         (<c>PowerShellMiddleware</c>, <c>CmdMiddleware</c>) is not registered here; call
///         <c>AddCliInvokeSpecializations</c> from that package alongside <c>AddCliInvoke</c>
///         when using <c>UsePowerShell()</c> or <c>UseCmd()</c>.
///     </para>
///     <para>
///         Every registration uses TryAdd semantics. A service your code registers before
///         calling <c>AddCliInvoke</c> is kept; the library does not replace it. Calling
///         <c>AddCliInvoke</c> again with a different lifetime does not re-register any
///         service. The first registration for each service type stays in the container.
///     </para>
/// </remarks>
public static class AddCliInvokeExtensions
{
    /// <summary>
    ///     Registers CliInvoke's core types and middleware in the DI container.
    /// </summary>
    /// <remarks>
    ///     Registrations use TryAdd semantics: a service your code registers before this
    ///     call is kept, and calling this method again with a different lifetime does not
    ///     re-register any service. The first registration for each service type wins.
    /// </remarks>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="lifetime">The service lifetime to use if specified; Scoped otherwise.</param>
    /// <returns>The updated service collection with the added CliInvoke services set up.</returns>
    public static IServiceCollection AddCliInvoke(this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
    {
        // Null configure means "register default invoker with no custom middleware".
        return services.ConfigureCliInvokeServices(configure: null, lifetime);
    }

    /// <param name="services">The service collection to add to.</param>
    extension(IServiceCollection services)
    {
        /// <summary>
        ///     Registers CliInvoke's core types and middleware in the DI container,
        ///     allowing fluent configuration of the middleware pipeline via a callback.
        /// </summary>
        /// <remarks>
        ///     The callback receives an <see cref="IProcessMiddlewareBuilder"/> and can compose
        ///     middleware using <c>UseMiddleware()</c>, <c>UseMiddleware&lt;T&gt;()</c>,
        ///     <c>UseLogging()</c>, <c>UsePostExitValidation()</c>, etc.
        ///     Registrations use TryAdd semantics: a service your code registers before this
        ///     call takes precedence, including <see cref="IProcessInvoker"/>.
        /// </remarks>
        /// <param name="configure">
        ///     A delegate that configures the middleware pipeline.
        /// </param>
        /// <param name="lifetime">The service lifetime to use if specified; Scoped otherwise.</param>
        /// <returns>The updated service collection with the added CliInvoke services set up.</returns>
        /// <exception cref="ArgumentNullException">
        ///     Thrown when <paramref name="configure"/> is <c>null</c>.
        /// </exception>
        public IServiceCollection AddCliInvoke(Action<IProcessMiddlewareBuilder> configure,
            ServiceLifetime lifetime = ServiceLifetime.Scoped)
        {
            ArgumentNullException.ThrowIfNull(configure);

            // configure is validated non-null here; the Core method accepts nullable
            // because the parameterless overload intentionally passes null.
            return services.ConfigureCliInvokeServices(configure, lifetime);
        }
    }

    extension(IServiceCollection services)
    {
        /// <summary>
        ///     Core implementation shared by both <see cref="AddCliInvoke(IServiceCollection, ServiceLifetime)"/>
        ///     and <see cref="AddCliInvoke(IServiceCollection, Action{IProcessMiddlewareBuilder}, ServiceLifetime)"/>.
        ///     When <paramref name="configure"/> is <c>null</c>, the default registration is a
        ///     <see cref="ProcessInvoker"/> with no custom middleware. Every registration here is
        ///     TryAdd, so an existing registration for a service type is left in place. Null is
        ///     intentionally allowed here because the parameterless public overload delegates to
        ///     this method without a configure callback.
        /// </summary>
        private IServiceCollection ConfigureCliInvokeServices(Action<IProcessMiddlewareBuilder>? configure,
            ServiceLifetime lifetime)
        {
            switch (lifetime)
            {
                case ServiceLifetime.Singleton:
                    services.TryAddSingleton<IFilePathResolver, FilePathResolver>();
                    services.RegisterBuiltInMiddleware(lifetime);
                    services.TryAddSingleton<IProcessResultValidator<ProcessResult>>(_ =>
                        new ProcessResultValidator<ProcessResult>(
                            [CommonValidationRules<ProcessResult>.ExitCodeZeroRule()]));
                    services.TryAddSingleton<IProcessResultValidator<BufferedProcessResult>>(_ =>
                        new ProcessResultValidator<BufferedProcessResult>(
                            [CommonValidationRules<BufferedProcessResult>.ExitCodeZeroRule()]));

                    services.TryAddSingleton<IExternalProcessFactory, ExternalProcessFactory>();
                    services.TryAddSingleton<IProcessConfigurationBuilder>(_ =>
                        new ProcessConfigurationBuilder(string.Empty));

                    if (configure is not null)
                    {
                        services.TryAddSingleton<IProcessInvoker>(sp =>
                        {
                            IExternalProcessFactory factory = sp.GetRequiredService<IExternalProcessFactory>();
                            ProcessMiddlewareBuilder builder = new(sp);
                            configure(builder);
                            IReadOnlyList<IProcessMiddleware> middlewareList = builder.Build();
                            return new ProcessInvoker(factory, middlewareList, null);
                        });
                    }
                    else
                    {
                        services.TryAddSingleton<IProcessInvoker, ProcessInvoker>();
                    }

                    services.TryAddSingleton<IRunnerConfigurationFactory,
                        RunnerConfigurationFactory>();
                    services.TryAddSingleton<IShellDetector, ShellDetector>();
                    break;
                case ServiceLifetime.Scoped:
                    services.TryAddScoped<IFilePathResolver, FilePathResolver>();
                    services.RegisterBuiltInMiddleware(lifetime);
                    services.TryAddScoped<IProcessResultValidator<ProcessResult>>(_ =>
                        new ProcessResultValidator<ProcessResult>(
                            [CommonValidationRules<ProcessResult>.ExitCodeZeroRule()]));
                    services.TryAddScoped<IProcessResultValidator<BufferedProcessResult>>(_ =>
                        new ProcessResultValidator<BufferedProcessResult>(
                            [CommonValidationRules<BufferedProcessResult>.ExitCodeZeroRule()]));

                    services.TryAddScoped<IExternalProcessFactory, ExternalProcessFactory>();
                    services.TryAddScoped<IProcessConfigurationBuilder>(_ =>
                        new ProcessConfigurationBuilder(string.Empty));

                    if (configure is not null)
                    {
                        services.TryAddScoped<IProcessInvoker>(sp =>
                        {
                            IExternalProcessFactory factory = sp.GetRequiredService<IExternalProcessFactory>();
                            ProcessMiddlewareBuilder builder = new(sp);
                            configure(builder);
                            IReadOnlyList<IProcessMiddleware> middlewareList = builder.Build();
                            return new ProcessInvoker(factory, middlewareList, null);
                        });
                    }
                    else
                    {
                        services.TryAddScoped<IProcessInvoker, ProcessInvoker>();
                    }

                    services.TryAddScoped<IRunnerConfigurationFactory,
                        RunnerConfigurationFactory>();
                    services.TryAddScoped<IShellDetector, ShellDetector>();
                    break;
                case ServiceLifetime.Transient:
                    services.TryAddTransient<IFilePathResolver, FilePathResolver>();
                    services.RegisterBuiltInMiddleware(lifetime);
                    services.TryAddTransient<IProcessResultValidator<ProcessResult>>(_ =>
                        new ProcessResultValidator<ProcessResult>(
                            [CommonValidationRules<ProcessResult>.ExitCodeZeroRule()]));
                    services.TryAddTransient<IProcessResultValidator<BufferedProcessResult>>(_ =>
                        new ProcessResultValidator<BufferedProcessResult>(
                            [CommonValidationRules<BufferedProcessResult>.ExitCodeZeroRule()]));

                    services.TryAddTransient<IExternalProcessFactory, ExternalProcessFactory>();
                    services.TryAddTransient<IProcessConfigurationBuilder>(_ =>
                        new ProcessConfigurationBuilder(string.Empty));

                    if (configure is not null)
                    {
                        services.TryAddTransient<IProcessInvoker>(sp =>
                        {
                            IExternalProcessFactory factory = sp.GetRequiredService<IExternalProcessFactory>();
                            ProcessMiddlewareBuilder builder = new(sp);
                            configure(builder);
                            IReadOnlyList<IProcessMiddleware> middlewareList = builder.Build();
                            return new ProcessInvoker(factory, middlewareList, null);
                        });
                    }
                    else
                    {
                        services.TryAddTransient<IProcessInvoker, ProcessInvoker>();
                    }

                    services.TryAddTransient<IRunnerConfigurationFactory,
                        RunnerConfigurationFactory>();
                    services.TryAddTransient<IShellDetector, ShellDetector>();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(lifetime),
                        lifetime,
                        null);
            }

            return services;
        }
    }

    /// <param name="services">The service collection to add to.</param>
    extension(IServiceCollection services)
    {
        /// <summary>
        ///     Registers CliInvoke's core built-in middleware types in the service collection so the
        ///     type-based <see cref="IProcessMiddlewareBuilder.UseMiddleware{T}"/> overload
        ///     (used by the convenience extensions <c>UseLogging</c> and the retry extensions)
        ///     can resolve them from the dependency injection container.
        /// </summary>
        /// <remarks>
        ///     All registrations use <see cref="ServiceCollectionDescriptorExtensions.TryAdd(IServiceCollection, ServiceDescriptor)"/>
        ///     so that a consumer-supplied registration for any of these types takes precedence. The
        ///     middleware lifetimes match the invoker lifetime to avoid capturing scoped services into a
        ///     singleton. <see cref="LoggingMiddleware"/> falls back to <see cref="NullLogger{T}.Instance"/>
        ///     when no <see cref="ILogger{T}"/> is registered. It resolves an optional
        ///     <c>Func&lt;string?, string&gt;</c> from the container and passes it to the
        ///     constructor as the redactor. Register that delegate in DI to use a central redactor
        ///     such as Microsoft's <c>Microsoft.Extensions.Compliance.Redaction</c>. Platform middleware
        ///     (<c>PowerShellMiddleware</c>, <c>CmdMiddleware</c>) is not registered here; users of the
        ///     CliInvoke.Specializations package register it via that package's
        ///     <c>AddCliInvokeSpecializations</c>.
        /// </remarks>
        /// <param name="lifetime">The service lifetime to register the middleware with.</param>
        private void RegisterBuiltInMiddleware(ServiceLifetime lifetime)
        {
            services.TryAdd(ServiceDescriptor.Describe(
                typeof(LoggingMiddleware),
                sp => new LoggingMiddleware(
                    sp.GetService<ILogger<LoggingMiddleware>>() ?? NullLogger<LoggingMiddleware>.Instance,
                    sp.GetService<Func<string?, string>>()),
                lifetime));

            services.TryAdd(ServiceDescriptor.Describe(
                typeof(RetryOptions),
                _ => RetryOptions.Default,
                lifetime));

            services.TryAdd(ServiceDescriptor.Describe(
                typeof(RetryMiddleware),
                sp => new RetryMiddleware(
                    sp.GetService<IRetryClassifier>() ?? RetryConditions.NonZeroExitCode(),
                    sp.GetService<RetryOptions>() ?? RetryOptions.Default),
                lifetime));
        }
    }
}
