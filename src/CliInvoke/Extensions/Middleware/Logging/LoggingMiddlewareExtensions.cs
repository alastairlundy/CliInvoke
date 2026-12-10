/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using Microsoft.Extensions.Logging.Abstractions;

namespace CliInvoke.Extensions.Middleware.Logging;

/// <summary>
///     Provides extension methods for configuring logging middleware.
/// </summary>
public static class LoggingMiddlewareExtensions
{
    /// <param name="builder">The middleware builder.</param>
    extension(IProcessMiddlewareBuilder builder)
    {
        /// <summary>
        ///     Adds <see cref="LoggingMiddleware"/> to the process invocation pipeline.
        /// </summary>
        /// <remarks>
        ///     The middleware resolves an <see cref="Microsoft.Extensions.Logging.ILogger{T}"/>
        ///     from the dependency injection container at pipeline build time.
        ///     When no logger is registered, <see cref="Microsoft.Extensions.Logging.Abstractions.NullLogger{T}.Instance"/>
        ///     is used as a no-op fallback.
        /// </remarks>
        /// <returns>The builder for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">
        ///     Thrown when <paramref name="builder"/> is <c>null</c>.
        /// </exception>
        public IProcessMiddlewareBuilder UseLogging()
        {
            ArgumentNullException.ThrowIfNull(builder);

            builder.UseMiddleware<LoggingMiddleware>();

            return builder;
        }

        /// <summary>
        ///     Adds <see cref="LoggingMiddleware"/> to the process invocation pipeline with a
        ///     caller-supplied redactor.
        /// </summary>
        /// <remarks>
        ///     With a <c>null</c> redactor, this uses the type-based registration path. The
        ///     dependency injection container supplies the logger and any registered
        ///     <c>Func&lt;string?, string&gt;</c> redactor. When a redactor is supplied, this
        ///     constructs the middleware with that delegate and uses
        ///     <see cref="NullLogger{T}.Instance"/> for logging, because the middleware builder
        ///     exposes no service resolver. To keep dependency injection logging, register the
        ///     redactor in the container and call the parameterless overload.
        /// </remarks>
        /// <param name="redactor">
        ///     The redactor applied to argument strings and captured output lines. Pass <c>null</c>
        ///     to use the built-in heuristic and resolve dependencies from the container.
        /// </param>
        /// <returns>The builder for fluent chaining.</returns>
        /// <exception cref="ArgumentNullException">
        ///     Thrown when <paramref name="builder"/> is <c>null</c>.
        /// </exception>
        public IProcessMiddlewareBuilder UseLogging(Func<string?, string>? redactor = null)
        {
            ArgumentNullException.ThrowIfNull(builder);

            if (redactor is null)
                return builder.UseMiddleware<LoggingMiddleware>();

            return builder.UseMiddleware(new LoggingMiddleware(
                NullLogger<LoggingMiddleware>.Instance, redactor));
        }
    }
}