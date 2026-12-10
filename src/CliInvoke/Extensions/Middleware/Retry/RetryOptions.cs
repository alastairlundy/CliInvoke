/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

namespace CliInvoke.Extensions.Middleware.Retry;

/// <summary>
///     Configuration options for retry middleware applied to process invocation.
/// </summary>
/// <remarks>
///     <para>
///         Register an instance of this type in the dependency injection container to customise retry
///         behaviour. When no instance is registered, <see cref="Default"/> is used. Each access to
///         <see cref="Default"/> returns a new instance with the documented defaults, and those
///         defaults cannot be mutated. Construct an instance to customise the values.
///     </para>
///     <para>
///         Standard input replay: a seekable input stream is read from its current position on the
///         first attempt and rewound to position 0 on each retry. The caller's original position
///         is restored when the retry loop ends. A non-seekable stream is not rewound or restored,
///         and a retry with such a stream throws <see cref="InvalidOperationException"/>. A
///         <c>null</c> source has nothing to replay.
///     </para>
/// </remarks>
public sealed class RetryOptions
{
    /// <summary>
    ///     Gets a new options instance with the default values: MaxAttempts = 3,
    ///     BaseDelay = 100 ms, and Strategy = Exponential.
    /// </summary>
    /// <remarks>
    ///     Each access returns a fresh instance, so the defaults cannot be mutated. Construct this
    ///     type with an object initializer to use different values.
    /// </remarks>
    public static RetryOptions Default => new();

    /// <summary>
    ///     Gets the maximum number of invocation attempts, including the initial attempt.
    /// </summary>
    /// <remarks>Must be at least 1. Values below 1 are rejected by <see cref="RetryMiddleware"/>.</remarks>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>
    ///     Gets the base delay applied between retry attempts.
    /// </summary>
    /// <remarks>Must be non-negative. Negative values are rejected by <see cref="RetryMiddleware"/>.</remarks>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    ///     Gets the backoff strategy used between retry attempts.
    /// </summary>
    public RetryBackoffStrategy Strategy { get; init; } = RetryBackoffStrategy.Exponential;
}
