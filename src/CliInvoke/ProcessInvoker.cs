/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

namespace CliInvoke;

/// <summary>
///     The default implementation of <see cref="IProcessInvoker" />, a safer way to execute processes.
/// </summary>
public class ProcessInvoker : IProcessInvoker
{
    private readonly ProcessInvocationPipeline _pipeline;
    private readonly MiddlewareChain _chain;

    /// <summary>
    ///     Instantiates a <see cref="ProcessInvoker" /> for creating and executing processes.
    /// </summary>
    /// <param name="externalProcessFactory">The factory used to create external processes.</param>
    public ProcessInvoker(IExternalProcessFactory externalProcessFactory)
        : this(externalProcessFactory, [], null)
    {
    }

    /// <summary>
    ///     Instantiates a <see cref="ProcessInvoker" /> for creating and executing processes
    ///     with middleware applied to every invocation, and pre-seeded middleware items
    ///     shared across every invocation's chain.
    /// </summary>
    /// <param name="externalProcessFactory">The factory used to create external processes.</param>
    /// <param name="middlewareSequence">The ordered middleware to apply before the terminal pipeline.</param>
    /// <param name="sharedItems">
    ///     Pre-seeded middleware items shared across every invocation's chain. Use this
    ///     to inject framework-level services (such as a logger)
    ///     that middleware can read from <see cref="InvocationContext.Middleware"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     Thrown if <paramref name="externalProcessFactory" /> or
    ///     <paramref name="middlewareSequence" /> is <see langword="null" />, or if
    ///     <paramref name="middlewareSequence" /> contains a <see langword="null" /> entry.
    /// </exception>
    public ProcessInvoker(
        IExternalProcessFactory externalProcessFactory,
        IEnumerable<IProcessMiddleware> middlewareSequence,
        MiddlewareItems? sharedItems)
    {
        ArgumentNullException.ThrowIfNull(externalProcessFactory);
        ArgumentNullException.ThrowIfNull(middlewareSequence);

        IReadOnlyList<IProcessMiddleware> materialized = [.. middlewareSequence];

        foreach (IProcessMiddleware middleware in materialized)
        {
            ArgumentNullException.ThrowIfNull(middleware, nameof(middlewareSequence));
        }

        _pipeline = new ProcessInvocationPipeline(externalProcessFactory);
        _chain = new MiddlewareChain(materialized, RunPipelineThroughContext, sharedItems);
    }

    /// <summary>
    ///     Terminal delegate that bridges the middleware chain to the pipeline.
    ///     Stores the typed result on the <see cref="InvocationContext.Result"/> property
    ///     so the caller can read it back after the chain completes.
    /// </summary>
    private async Task RunPipelineThroughContext(InvocationContext ctx)
    {
        ProcessResult result = ctx.Mode switch
        {
            InvocationMode.Raw => await _pipeline.InvokeAsync<ProcessResult>(ctx).ConfigureAwait(false),
            InvocationMode.Buffered => await _pipeline.InvokeAsync<BufferedProcessResult>(ctx).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"Unsupported invocation mode: {ctx.Mode}")
        };

        ctx.Result = result;
    }

    /// <summary>
    ///     Executes the invocation through the middleware chain when middleware is present,
    ///     or directly through the pipeline when no middleware is configured.
    /// </summary>
    private async Task<TResult> InvokeThroughChainAsync<TResult>(InvocationContext ctx) where TResult : ProcessResult
    {
        await _chain.RunAsync(ctx, ctx.CancellationToken).ConfigureAwait(false);

        if (ctx.Result is null)
        {
            throw new InvalidOperationException(Resources.Exceptions_Middleware_ChainCompletedWithoutResult);
        }

        return (TResult)ctx.Result;
    }

    /// <summary>
    ///     Runs the process asynchronously, waits for exit, and safely disposes of the Process before
    ///     returning.
    /// </summary>
    /// <remarks>
    ///     Raw mode does not capture output. When <paramref name="processConfiguration"/> has
    ///     <see cref="ProcessConfiguration.OutputRedirection"/> enabled, the pipeline
    ///     forces it off for the invocation so the child inherits the parent's handles
    ///     instead of writing to a pipe that Raw mode never drains (the raw-mode pipe
    ///     deadlock). Nothing readable is lost: no public Raw-mode surface exposes
    ///     output. To capture output, use
    ///     <see cref="ExecuteBufferedAsync(ProcessConfiguration, ProcessExitConfiguration?, CancellationToken)"/>.
    ///     Direct <see cref="CliInvoke.Core.Processes.IExternalProcess.WaitForExitOrTimeoutAsync(CancellationToken)"/>
    ///     users bypass this normalization — see that member's remarks.
    /// </remarks>
    /// <param name="processConfiguration">The configuration to use for the process.</param>
    /// <param name="processExitConfiguration">
    ///     The exit configuration to use for the process, or
    ///     <c>ProcessExitConfiguration.Default</c> (equivalent to
    ///     <c>new ProcessExitConfiguration()</c>, which allows unexpected-exit exceptions)
    ///     if null. For the suppressing flavour, pass
    ///     <see cref="ProcessExitConfigurationCreationExtensions.CreateGraceful()" />.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation if required.</param>
    /// <returns>The Process Results from running the process.</returns>
    /// <exception cref="FileNotFoundException">
    ///     Thrown if the file, with the file name of the process to be
    ///     executed, is not found.
    /// </exception>
    /// <exception cref="CliInvoke.Core.Exceptions.ProcessValidationException">
    ///     Thrown when a validation rule in
    ///     <see cref="ProcessExitConfiguration.ValidationRules" /> rejects the process
    ///     result.
    /// </exception>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    [UnsupportedOSPlatform("browser")]
    public async Task<ProcessResult> ExecuteAsync(ProcessConfiguration processConfiguration,
        ProcessExitConfiguration? processExitConfiguration = null,
        CancellationToken cancellationToken = default)
    {
        InvocationContext ctx = new InvocationContext(
            processConfiguration,
            processExitConfiguration ?? ProcessExitConfiguration.Default,
            InvocationMode.Raw,
            cancellationToken);

        return await InvokeThroughChainAsync<ProcessResult>(ctx).ConfigureAwait(false);
    }

    /// <summary>
    ///     Runs the process asynchronously with Standard Output and Standard Error Redirection,
    ///     gets Standard Output and Standard Error as Strings, waits for exit, and safely disposes of the
    ///     Process before returning.
    /// </summary>
    /// <param name="processConfiguration">The configuration to use for the process.</param>
    /// <param name="processExitConfiguration">
    ///     The exit configuration to use for the process, or
    ///     <c>ProcessExitConfiguration.Default</c> (equivalent to
    ///     <c>new ProcessExitConfiguration()</c>, which allows unexpected-exit exceptions)
    ///     if null. For the suppressing flavour, pass
    ///     <see cref="ProcessExitConfigurationCreationExtensions.CreateGraceful()" />.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation if required.</param>
    /// <returns>The Buffered Process Results from running the process.</returns>
    /// <exception cref="ProcessValidationException">
    ///     Thrown when a validation rule in
    ///     <see cref="ProcessExitConfiguration.ValidationRules" /> rejects the process result.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     On net11.0, thrown before the child is launched when
    ///     <paramref name="processConfiguration" /> has <c>NullStandardHandles</c> set to
    ///     <see langword="true" />, or when middleware produces such a configuration.
    ///     Buffered capture needs redirected output to return.
    /// </exception>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    [UnsupportedOSPlatform("browser")]
    public async Task<BufferedProcessResult> ExecuteBufferedAsync(
        ProcessConfiguration processConfiguration,
        ProcessExitConfiguration? processExitConfiguration = null,
        CancellationToken cancellationToken = default)
    {
        InvocationContext ctx = new InvocationContext(
            processConfiguration,
            processExitConfiguration ?? ProcessExitConfiguration.Default,
            InvocationMode.Buffered,
            cancellationToken);

        return await InvokeThroughChainAsync<BufferedProcessResult>(ctx).ConfigureAwait(false);
    }
}