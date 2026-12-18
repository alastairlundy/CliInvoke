/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Core.Processes;
using CliInvoke.Core.Validation;

namespace CliInvoke;

/// <summary>
///     The internal pipeline that owns the five-line execution skeleton
///     (factory, start, wait or capture, dispose). The four invoker modules
///     collapse to wrappers that call this class.
/// </summary>
internal class ProcessInvocationPipeline
{
    private readonly IExternalProcessFactory _externalProcessFactory;

    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessInvocationPipeline"/> class.
    /// </summary>
    /// <param name="externalProcessFactory">The factory used to create external processes.</param>
    internal ProcessInvocationPipeline(IExternalProcessFactory externalProcessFactory)
    {
        _externalProcessFactory = externalProcessFactory;
    }

    /// <summary>
    ///     Invokes a process using the specified invocation context and returns the result.
    /// </summary>
    /// <typeparam name="TResult">The type of process result to return.</typeparam>
    /// <param name="ctx">The process invocation context containing configuration and mode.</param>
    /// <returns>The process result of type <typeparamref name="TResult"/>.</returns>
    public async Task<TResult> InvokeAsync<TResult>(InvocationContext ctx)
        where TResult : ProcessResult
    {
#if NET11_0
        // Buffered capture returns redirected output. A null-handle configuration has no
        // redirected output to return. Its ProcessConfiguration need not set
        // OutputRedirection, so construction validation cannot reject this
        // combination. Reject here, before the factory creates the child.
        // Middleware runs before this point, so this check also covers a
        // configuration that middleware produced.
        if (ctx.Mode == InvocationMode.Buffered && ctx.Configuration.NullStandardHandles)
        {
            throw new ArgumentException(
                "NullStandardHandles cannot be used with buffered capture.",
                nameof(ctx));
        }
#endif

        long? truncationCap = ctx.ExitConfiguration.MaxBufferedOutputBytes;

        // Raw mode waits for exit without draining redirected output, so a redirected pipe nobody reads fills up and blocks
        // the child (the raw-mode pipe deadlock). Force redirection off for the invocation — the same protective normalisation the
        // Specialisations shell middleware applies — so the child inherits the parent's handles instead. Buffered mode is untouched:
        // it drains concurrently via the capture methods. A member-wise copy (not a builder round-trip) preserves the
        // source configuration exactly, including null env-var removal values.
        ProcessConfiguration configuration = ctx.Configuration;
        if (ctx.Mode == InvocationMode.Raw && configuration.OutputRedirection)
        {
            configuration = ProcessConfigurationDerivation
                .WithOutputRedirectionDisabled(configuration);
        }

        IExternalProcess externalProcess = _externalProcessFactory.CreateExternalProcess(
            configuration, ctx.ExitConfiguration);

        static void ValidateResult<TProcessResult>(TProcessResult result, ProcessExitConfiguration? exitConfiguration)
            where TProcessResult : ProcessResult
        {
            if (exitConfiguration is null)
                return;

            ValidationRule<ProcessResult>[] rules = exitConfiguration.ValidationRules;
            
            if (rules.Length == 0)
                return;

            List<string> failures = [];

            foreach (ValidationRule<ProcessResult> rule in rules)
            {
                if (!rule.Predicate(result))
                    failures.Add($"{rule.Name}: {rule.GetFailureMessage(result)}");
            }

            if (failures.Count > 0)
                throw new ProcessValidationException(result,
                    "Process result failed validation: " + string.Join("; ", failures));
        }

        try
        {
            if (ctx.Mode == InvocationMode.FireAndForget)
            {
                if (typeof(TResult) != typeof(ProcessResult))
                {
                    throw new InvalidOperationException(
                        $"FireAndForget mode only supports {nameof(ProcessResult)} results, not {typeof(TResult).Name}.");
                }

                int processId = externalProcess.Start();

                return (TResult)new ProcessResult(
                    externalProcess.Configuration.TargetFilePath,
                    0,
                    processId,
                    DateTime.UtcNow,
                    DateTime.UtcNow,
                    canceled: false,
                    signal: null);
            }

            // Raw awaits process exit (it does not drain redirected output). Buffered must be
            // started WITHOUT awaiting exit so the capture methods can read the redirected streams
            // concurrently with waiting for exit; awaiting exit first would deadlock when a child writes
            // more than the OS pipe buffer and nothing is draining it yet.
            if (ctx.Mode == InvocationMode.Raw)
                await externalProcess.StartAsync(ctx.CancellationToken).ConfigureAwait(false);
            else
                externalProcess.Start();

            // FireAndForget returns above (lines 46-63) without waiting.
            // Only Raw and Buffered reach this switch.
            TResult result = ctx.Mode switch
            {
                InvocationMode.Raw => (TResult)await externalProcess.WaitForExitOrTimeoutAsync(
                    ctx.CancellationToken).ConfigureAwait(false),
                InvocationMode.Buffered => (TResult)(object)await externalProcess
                    .CaptureBufferedResultAsync(
                        ctx.CancellationToken, truncationCap, truncationCap).ConfigureAwait(false),
                _ => throw new InvalidOperationException($"Unsupported invocation mode: {ctx.Mode}")
            };

            ValidateResult(result, ctx.ExitConfiguration);

            return result;
        }
        finally
        {
            externalProcess.Dispose();
        }
    }
}