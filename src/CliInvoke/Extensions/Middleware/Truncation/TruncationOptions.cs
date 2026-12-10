/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

namespace CliInvoke.Extensions.Middleware.Truncation;

/// <summary>
///     Configuration options for <see cref="OutputTruncationMiddleware"/>.
/// </summary>
/// <remarks>
///     Unlike the built-in middleware options, this type is not registered in the dependency
///     injection container by default. <see cref="OutputTruncationMiddleware"/> is opt-in, so the
///     options instance is supplied directly when configuring the pipeline via the
///     <c>UseOutputTruncation</c> extension method on <see cref="OutputTruncationMiddlewareExtensions"/>.
/// </remarks>
public sealed class TruncationOptions
{
    private long _maxBytes = 1_048_576;

    /// <summary>
    ///     Gets a new options instance with a 1 MB per-stream cap.
    /// </summary>
    /// <remarks>
    ///     Each access returns a fresh instance with the defaults documented here. Those defaults
    ///     cannot be mutated. Construct an instance with an object initializer to use a different
    ///     cap.
    /// </remarks>
    public static TruncationOptions Default => new();

    /// <summary>
    ///     Gets the maximum number of bytes retained per output stream
    ///     (standard output and standard error) before capture-time truncation occurs.
    /// </summary>
    /// <remarks>
    ///     A single value bounds both streams. The default of 1 MB bounds memory growth out of the
    ///     box. Construct an instance with an object initializer to set a different cap.
    ///     A value of 0 produces empty captured text and sets the truncated flag. Negative values
    ///     are rejected because they disable the cap in the buffered-capture path.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the assigned value is negative.</exception>
    public long MaxBytes
    {
        get => _maxBytes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _maxBytes = value;
        }
    }
}
