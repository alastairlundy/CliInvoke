/*
    CliInvoke.Core
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using CliInvoke.Core.Validation;

namespace CliInvoke.Core;

/// <summary>
/// Provides extension methods to configure process exit scenarios for applications
/// using the CliInvoke.
/// </summary>
public static class ProcessExitConfigurationCreationExtensions
{
    extension(ProcessExitConfiguration)
    {
        /// <summary>
        /// Provides a default instance of <see cref="ProcessExitConfiguration"/>, equivalent
        /// to <c>new ProcessExitConfiguration()</c>: the standard timeout policy, a graceful
        /// cancellation exit, and exception behaviour that allows unexpected-exit exceptions
        /// to propagate.
        /// </summary>
        /// <remarks>
        /// This is the constructor default, not the suppressing flavour. Cancellation-driven
        /// exceptions are still not thrown, because
        /// <see cref="ProcessExitConfiguration.CancellationThrowsException" /> is
        /// <see langword="false" />; unexpected-exit exceptions, however, are governed by
        /// <see cref="ProcessExitConfiguration.ExceptionBehaviour" /> and are allowed. For the
        /// suppressing flavour — where unexpected-exit exceptions are swallowed — use
        /// <see cref="CreateGraceful()" />.
        /// </remarks>
        public static ProcessExitConfiguration Default
            => new ProcessExitConfiguration();

        /// <summary>
        /// Creates a new instance of <see cref="ProcessExitConfiguration"/> with the specified timeout policy, cancellation exit behaviour, and exception handling settings.
        /// </summary>
        /// <param name="timeoutPolicy">The timeout policy that determines the allowed execution duration for the process.</param>
        /// <param name="cancellationExitBehaviour">The behaviour to apply when the process is cancelled. Defaults to <see cref="ProcessExitBehaviour.GracefulExit"/>.</param>
        /// <param name="suppressExceptions">Indicates whether exceptions should be suppressed during the process exit. Defaults to false.</param>
        /// <returns>A configured <see cref="ProcessExitConfiguration"/> instance with the specified settings.</returns>
        /// <remarks>
        /// <paramref name="suppressExceptions" /> controls two settings at once. When it is
        /// <see langword="false" />, unexpected-exit exceptions are allowed
        /// (<see cref="ProcessExceptionBehaviour.AllowExceptionsIfUnexpected" />) and
        /// <see cref="ProcessExitConfiguration.CancellationThrowsException" /> is set to
        /// <see langword="true" />, so cancellation raises an
        /// <see cref="OperationCanceledException" />. When it is
        /// <see langword="true" />, unexpected-exit exceptions are suppressed and
        /// <see cref="ProcessExitConfiguration.CancellationThrowsException" /> is
        /// <see langword="false" />.
        /// This differs from the constructor default, where
        /// <see cref="ProcessExitConfiguration.CancellationThrowsException" /> is
        /// <see langword="false" />. To allow unexpected-exit exceptions without throwing
        /// on cancellation, use the <see cref="ProcessExitConfiguration" /> constructor
        /// directly.
        /// </remarks>
        public static ProcessExitConfiguration Create(ProcessTimeoutPolicy timeoutPolicy,
            ProcessExitBehaviour cancellationExitBehaviour = ProcessExitBehaviour.GracefulExit,
            bool suppressExceptions = false)
        {
            return new ProcessExitConfiguration(timeoutPolicy,
                cancellationExitBehaviour,
                suppressExceptions ? ProcessExceptionBehaviour.SuppressExceptions : 
                    ProcessExceptionBehaviour.AllowExceptionsIfUnexpected,
                !suppressExceptions);
        }

        /// <summary>
        /// Creates a default graceful <see cref="ProcessExitConfiguration"/> instance using a standard timeout policy.
        /// </summary>
        /// <remarks>
        /// With this configuration, a timeout or cancellation kill returns a result with
        /// <c>Canceled</c> set to <see langword="true" /> instead of throwing, and
        /// unexpected-exit exceptions are suppressed
        /// (<see cref="ProcessExceptionBehaviour.SuppressExceptions" />). This differs from
        /// <c>Default</c>, which matches the constructor
        /// default and allows unexpected-exit exceptions.
        /// </remarks>
        /// <returns>A <see cref="ProcessExitConfiguration"/> object configured to perform a graceful exit with the default timeout policy.</returns>
        public static ProcessExitConfiguration CreateGraceful()
            => ProcessExitConfiguration.CreateGraceful(ProcessTimeoutPolicy.Default);

        /// <summary>
        /// Creates a default graceful <see cref="ProcessExitConfiguration"/> instance using the specified timeout policy.
        /// </summary>
        /// <remarks>
        /// With this configuration, a timeout or cancellation kill returns a result with
        /// <c>Canceled</c> set to <see langword="true" /> instead of throwing, and
        /// unexpected-exit exceptions are suppressed
        /// (<see cref="ProcessExceptionBehaviour.SuppressExceptions" />). This differs from
        /// <c>Default</c>, which matches the constructor
        /// default and allows unexpected-exit exceptions.
        /// </remarks>
        /// <param name="timeoutPolicy">The <see cref="ProcessTimeoutPolicy"/> instance to define the timeout settings for the process exit.</param>
        /// <returns>A <see cref="ProcessExitConfiguration"/> object configured to perform a graceful exit using the specified timeout policy.</returns>
        public static ProcessExitConfiguration CreateGraceful(ProcessTimeoutPolicy timeoutPolicy)
            => ProcessExitConfiguration.Create(timeoutPolicy,  ProcessExitBehaviour.GracefulExit,
                true);

        /// <summary>
        /// Creates a default forceful <see cref="ProcessExitConfiguration"/> instance using a standard timeout policy.
        /// </summary>
        /// <returns>A <see cref="ProcessExitConfiguration"/> object configured to perform a forceful exit with the default timeout policy.</returns>
        public static ProcessExitConfiguration CreateForceful()
            => ProcessExitConfiguration.CreateForceful(ProcessTimeoutPolicy.Default);

        /// <summary>
        /// Creates a forceful <see cref="ProcessExitConfiguration"/> instance using the default timeout policy.
        /// A forceful exit ensures that the process is terminated without waiting for any ongoing operations or clean-up.
        /// </summary>
        /// <returns>A <see cref="ProcessExitConfiguration"/> object configured for a forceful exit with the default timeout policy.</returns>
        public static ProcessExitConfiguration CreateForceful(ProcessTimeoutPolicy timeoutPolicy)
            => ProcessExitConfiguration.Create(new ProcessTimeoutPolicy(
                timeoutPolicy.TimeoutThreshold, timeoutPolicy.Enabled,
                ProcessExitBehaviour.ForcefulExit));

        /// <summary>
        /// Creates a new <see cref="ProcessExitConfiguration"/> with the specified validation rules,
        /// replacing any existing rules while preserving all other properties.
        /// </summary>
        /// <param name="config">The source configuration to copy from.</param>
        /// <param name="rules">The validation rules to apply to the process result.</param>
        /// <returns>A new configuration instance with the updated validation rules.</returns>
        public static ProcessExitConfiguration WithValidationRules(ProcessExitConfiguration config, params ValidationRule<ProcessResult>[] rules)
        {
            return CopyWithDelta(config, validationRules: rules);
        }

        /// <summary>
        /// Creates a new <see cref="ProcessExitConfiguration"/> with the specified buffer cap,
        /// preserving all other properties.
        /// </summary>
        /// <param name="config">The source configuration to copy from.</param>
        /// <param name="cap">The maximum number of bytes to buffer for each of standard output and standard error, or <c>null</c> for unbounded. A value of 0 yields empty captured text.</param>
        /// <returns>A new configuration instance with the updated buffer cap. An explicit <c>null</c>
        /// <paramref name="cap"/> clears any cap inherited from <paramref name="config"/>.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="cap"/> is negative.</exception>
        public static ProcessExitConfiguration WithMaxBufferedOutputBytes(ProcessExitConfiguration config, long? cap)
        {
            if (cap < 0)
                throw new ArgumentOutOfRangeException(nameof(cap), cap,
                    "Buffered output cap must not be negative.");

            return CopyWithDelta(config, maxBufferedOutputBytes: cap, replaceMaxBufferedOutputBytes: true);
        }

        private static ProcessExitConfiguration CopyWithDelta(
            ProcessExitConfiguration source,
            ValidationRule<ProcessResult>[]? validationRules = null,
            long? maxBufferedOutputBytes = null,
            bool replaceMaxBufferedOutputBytes = false)
        {
            return new ProcessExitConfiguration(
                source.TimeoutPolicy,
                source.RequestedCancellationExitBehaviour,
                source.ExceptionBehaviour,
                source.CancellationThrowsException)
            {
                ValidationRules = validationRules ?? source.ValidationRules,
                MaxBufferedOutputBytes =
                    replaceMaxBufferedOutputBytes
                        ? maxBufferedOutputBytes
                        : source.MaxBufferedOutputBytes
            };
        }
    }
}
