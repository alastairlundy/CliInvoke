/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

namespace CliInvoke.Extensions.Middleware.Retry;

/// <summary>
///     Middleware that re-invokes the pipeline while the result is retryable and attempts remain,
///     applying the configured backoff between attempts.
/// </summary>
/// <remarks>
///     <para>
///         Retries apply only to results classified as retryable by the configured
///         <see cref="IRetryClassifier"/>. Exceptions thrown by the downstream pipeline propagate
///         directly to the caller without being retried. Cancellation of the backoff delay surfaces
///         as <see cref="CliInvokeCanceledException"/> with the original
///         <see cref="OperationCanceledException"/> as its inner exception. It does not consume a
///         retry attempt and is not swallowed.
///     </para>
///     <para>
///         Standard input replay: when the configured input stream is seekable, its position is
///         recorded before the first attempt. The first attempt reads from that position, and each
///         retry starts from position 0 so the payload is replayed. The recorded position is
///         restored when the retry loop ends, on success, on exhausted attempts, and when an
///         exception escapes. A non-seekable stream is neither rewound nor restored; a retry with
///         such a stream throws <see cref="InvalidOperationException"/> where the retry starts.
///     </para>
///     <para>
///         <see cref="MiddlewareItems"/> persist across attempts. This middleware does not clear
///         <see cref="InvocationContext.Result"/> between attempts. A downstream link that returns
///         without setting a result leaves the previous attempt's result in place.
///     </para>
///     <para>
///         Retries by default for classified (retryable) failures; callers should avoid this middleware
///         for non-idempotent invocations.
///     </para>
///     <para>
///         This middleware applies to the <c>ProcessInvoker</c> pattern only; <c>IExternalProcess</c>
///         bypasses middleware entirely.
///     </para>
/// </remarks>
internal sealed class RetryMiddleware : IProcessMiddleware
{
    private readonly IRetryClassifier _retryClassifier;
    private readonly RetryOptions _options;

    /// <summary>
    ///     Initialises a new instance of the <see cref="RetryMiddleware"/> class.
    /// </summary>
    /// <param name="retryClassifier">The classifier that decides whether a result is retryable.</param>
    /// <param name="options">The retry options (attempts, base delay, strategy).</param>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="retryClassifier"/> or <paramref name="options"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="options"/>.<see cref="RetryOptions.MaxAttempts"/> is less than 1, since
    ///     zero or negative attempts would be meaningless and the <c>do</c> loop would still run once, or when
    ///     <paramref name="options"/>.<see cref="RetryOptions.BaseDelay"/> is negative (which would make the
    ///     first <see cref="Task.Delay(TimeSpan)"/> throw).
    /// </exception>
    public RetryMiddleware(IRetryClassifier retryClassifier, RetryOptions options)
    {
        ArgumentNullException.ThrowIfNull(retryClassifier);
        ArgumentNullException.ThrowIfNull(options);

        if (options.MaxAttempts < 1)
            throw new ArgumentOutOfRangeException(
                nameof(options),
                Resources.Exceptions_RetryMiddleware_RetryOptions_MaxAttempts_GreaterThanOrEqualToOne);

        if (options.BaseDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(options),
                Resources.Excpetions_RetryMiddleware_RetryOptions_BaseDelay_NotNegative);

        _retryClassifier = retryClassifier;
        _options = options;
    }

    /// <inheritdoc />
    public async Task InvokeAsync(InvocationContext context, Func<InvocationContext, Task> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        Stream? source = context.Configuration.StandardInput?.BaseStream;
        bool restorePosition = source is not null && source.CanSeek;
        long originalPosition = restorePosition ? source!.Position : 0;
        int attempts = 0;

        try
        {
            do
            {
                if (attempts > 0)
                    ResetStandardInputForRetry(context);

                await next(context).ConfigureAwait(false);

                attempts++;

                if (context.Result is null)
                    return;

                if (!_retryClassifier.ShouldRetry(context.Result))
                    return;

                if (attempts >= _options.MaxAttempts)
                    return;

                TimeSpan delay = ComputeDelay(attempts, _options);

                try
                {
                    await Task.Delay(delay, context.CancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException exception)
                {
                    throw NormalizeBackoffCancellation(exception);
                }
            }
            while (attempts < _options.MaxAttempts);
        }
        finally
        {
            if (restorePosition)
                source!.Position = originalPosition;
        }
    }

    // A previous attempt's stdin copy consumed the source stream to its end; replaying without
    // rewinding would send empty input to the child. Non-seekable sources cannot be rewound, so
    // they fail loudly here - at the moment a retry would occur - instead of silently corrupting.
    // InvokeAsync restores the caller's position after the loop when the stream is seekable.
    private static void ResetStandardInputForRetry(InvocationContext context)
    {
        Stream? source = context.Configuration.StandardInput?.BaseStream;

        if (source is null)
            return;

        if (source.CanSeek)
        {
            source.Position = 0;
            return;
        }

        throw new InvalidOperationException(Resources.Exceptions_RetryMiddleware_NonSeekableStandardInput);
    }

    // Task.Delay's cancellation comes from this middleware's backoff wait, not a child process.
    // Wrap it in the exception the process pipeline uses for caller cancellation, keeping the
    // original exception and token for diagnostics.
    private static CliInvokeCanceledException NormalizeBackoffCancellation(
        OperationCanceledException exception)
        => new(exception.Message, exception, exception.CancellationToken, 0, null, TimeSpan.Zero);

    // The maximum delay Task.Delay accepts; larger values throw ArgumentOutOfRangeException.
    // ComputeDelay clamps to this so an aggressive exponential configuration cannot break the retry loop.
    private static readonly TimeSpan MaxTaskDelay = TimeSpan.FromMilliseconds(int.MaxValue);

    internal static TimeSpan ComputeDelay(int completedAttempts, RetryOptions options)
    {
        try
        {
            TimeSpan delay = options.Strategy switch
            {
                RetryBackoffStrategy.Fixed => options.BaseDelay,
                RetryBackoffStrategy.Exponential =>
                    TimeSpan.FromTicks(checked(options.BaseDelay.Ticks * (long)Math.Pow(2, completedAttempts - 1))),
                RetryBackoffStrategy.Linear =>
                    TimeSpan.FromTicks(checked(options.BaseDelay.Ticks * completedAttempts)),
                _ => options.BaseDelay
            };

            return delay > MaxTaskDelay ? MaxTaskDelay : delay;
        }
        catch (OverflowException)
        {
            return MaxTaskDelay;
        }
    }
}
