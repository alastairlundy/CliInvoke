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
///     Represents configuration information about the exit behaviour of a process, including timeout
///     policy and result validation.
/// </summary>
public class ProcessExitConfiguration : IEquatable<ProcessExitConfiguration>
{
    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessExitConfiguration" /> class with default
    ///     timeout policy and result validation.
    /// </summary>
    public ProcessExitConfiguration()
    {
        TimeoutPolicy = ProcessTimeoutPolicy.Default;
        RequestedCancellationExitBehaviour = ProcessExitBehaviour.GracefulExit;
        CancellationThrowsException = false;
        ExceptionBehaviour = ProcessExceptionBehaviour.AllowExceptionsIfUnexpected;
    }

    /// <summary>
    ///     Initialises an exit configuration with the specified timeout threshold and default behaviours.
    /// </summary>
    /// <param name="timeoutTimeSpan">The threshold after which the process is cancelled.</param>
    public ProcessExitConfiguration(TimeSpan timeoutTimeSpan)
    {
        TimeoutPolicy = ProcessTimeoutPolicy.FromTimeSpan(timeoutTimeSpan);
        RequestedCancellationExitBehaviour = ProcessExitBehaviour.GracefulExit;
        CancellationThrowsException = false;
        ExceptionBehaviour = ProcessExceptionBehaviour.AllowExceptionsIfUnexpected;
    }

    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessExitConfiguration" /> class with the
    ///     specified timeout policy and result validation.
    /// </summary>
    /// <param name="timeoutPolicy">The timeout policy to apply to the process.</param>
    /// <param name="requestedCancellationExitBehaviour">The exit behaviour to apply when the process is cancelled.</param>
    /// <param name="exceptionBehaviour">Determines how exceptions raised during process execution are handled.</param>
    /// <param name="cancellationThrowsException">
    ///     When <c>true</c>, a cancellation request during process execution throws the
    ///     underlying <see cref="OperationCanceledException" /> instead of returning a result
    ///     with <c>Canceled</c> set to <see langword="true" />.
    /// </param>
    public ProcessExitConfiguration(ProcessTimeoutPolicy timeoutPolicy, 
        ProcessExitBehaviour requestedCancellationExitBehaviour = ProcessExitBehaviour.GracefulExit,
        ProcessExceptionBehaviour exceptionBehaviour = ProcessExceptionBehaviour.AllowExceptionsIfUnexpected,
        bool cancellationThrowsException = false)
    {
        TimeoutPolicy = timeoutPolicy;
        RequestedCancellationExitBehaviour = requestedCancellationExitBehaviour;
        CancellationThrowsException = cancellationThrowsException;
        ExceptionBehaviour = exceptionBehaviour;
    }
    
    /// <summary>
    ///     Gets the timeout policy applied to the process.
    /// </summary>
    public ProcessTimeoutPolicy TimeoutPolicy { get; }

    /// <summary>
    /// Gets the <see cref="ProcessExitBehaviour" /> value that determines the behaviour
    /// when a cancellation request is issued for the process.
    /// </summary>
    /// <remarks>
    /// Options include waiting for the process to exit, attempting a graceful exit, or forcing
    /// termination. The default behaviour is <see cref="ProcessExitBehaviour.GracefulExit" />.
    /// Note that a <see cref="ProcessExitBehaviour.GracefulExit" /> interrupt is best-effort on
    /// Windows — a console-host caller typically cannot attach to the child's console, so no
    /// signal is delivered and the child is force-terminated; on Unix, SIGTERM is delivered
    /// and the exit is genuinely graceful.
    /// </remarks>
    public ProcessExitBehaviour RequestedCancellationExitBehaviour { get; }

    /// <summary>
    /// Gets the <see cref="ProcessExceptionBehaviour" /> value that determines how exceptions
    /// are handled during process execution.
    /// </summary>
    /// <remarks>This property controls whether exceptions are suppressed,
    /// always allowed, or allowed only if they are unexpected.</remarks>
    public ProcessExceptionBehaviour ExceptionBehaviour { get; }

    /// <summary>
    /// Gets a value indicating whether a cancellation request during process execution
    /// will throw an exception.
    /// </summary>
    /// <remarks>
    /// When <c>true</c>, any <see cref="OperationCanceledException" /> raised by the
    /// cancellation machinery (whether the cancellation was user-requested or
    /// timer-driven) propagates to the caller, overriding
    /// <see cref="ExceptionBehaviour" /> for cancellation-driven exceptions. When
    /// <c>false</c> (the default), cancellation-driven exceptions are governed by
    /// <see cref="ExceptionBehaviour" /> and the process simply exits with a result whose
    /// <c>Canceled</c> flag is set.
    /// </remarks>
    public bool CancellationThrowsException { get; }

    /// <summary>
    ///     Gets the self-describing validation rules applied to the process result after the process
    ///     exits.
    /// </summary>
    /// <remarks>
    ///     These rules are evaluated by the invocation pipeline once the process result is produced. A
    ///     failing rule causes the pipeline to throw a
    ///     <see cref="CliInvoke.Core.Exceptions.ProcessValidationException" />. This property is
    ///     intentionally excluded from <see cref="ProcessExitConfiguration"/>'s Equals method and
    ///     <see cref="GetHashCode" /> because validation rules are delegate-based and are not
    ///     value-compared.
    /// </remarks>
    public ValidationRule<ProcessResult>[] ValidationRules { get; init; } = [];

    /// <summary>
    ///     Gets the maximum number of bytes to buffer for each of standard output and standard
    ///     error; the cap is applied independently to each stream. When <c>null</c>,
    ///     the output is unbounded. This property participates in equality comparisons.
    /// </summary>
    /// <remarks>
    ///     A value of 0 yields empty captured text and sets the truncated flag. Negative values
    ///     are rejected because they disable the cap in the buffered-capture path.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the assigned value is negative.</exception>
    public long? MaxBufferedOutputBytes
    {
        get => _maxBufferedOutputBytes;
        init
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value,
                    "Buffered output cap must not be negative.");

            _maxBufferedOutputBytes = value;
        }
    }

    private long? _maxBufferedOutputBytes;

    /// <summary>
    ///     Determines whether the specified <see cref="ProcessExitConfiguration" /> is equal to the
    ///     current instance.
    /// </summary>
    /// <param name="other">
    ///     The <see cref="ProcessExitConfiguration" /> to compare with the current
    ///     instance.
    /// </param>
    /// <returns>
    ///     <c>true</c> if the specified object is equal to the current instance; otherwise,
    ///     <c>false</c>.
    /// </returns>
    public bool Equals(ProcessExitConfiguration? other)
    {
        if (other is null)
            return false;

        return TimeoutPolicy.Equals(other.TimeoutPolicy) &&
               CancellationThrowsException == other.CancellationThrowsException &&
               ExceptionBehaviour == other.ExceptionBehaviour &&
               RequestedCancellationExitBehaviour ==  other.RequestedCancellationExitBehaviour &&
               MaxBufferedOutputBytes == other.MaxBufferedOutputBytes;
    }

    /// <summary>
    ///     Determines whether the specified object is equal to the current instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current instance.</param>
    /// <returns>
    ///     <c>true</c> if the specified object is equal to the current instance; otherwise,
    ///     <c>false</c>.
    /// </returns>
    public override bool Equals(object? obj)
    {
        if (obj is null)
            return false;

        if (obj is ProcessExitConfiguration exitInfo)
            return Equals(exitInfo);

        return false;
    }

    /// <summary>
    ///     Returns a hash code for the current instance.
    /// </summary>
    /// <returns>The hash code for the current instance.</returns>
    public override int GetHashCode()
    {
        return HashCode.Combine(TimeoutPolicy, CancellationThrowsException,
            RequestedCancellationExitBehaviour,
            ExceptionBehaviour, MaxBufferedOutputBytes);
    }

    /// <summary>
    ///     Determines whether two <see cref="ProcessExitConfiguration" /> instances are equal.
    /// </summary>
    /// <param name="left">The first <see cref="ProcessExitConfiguration" /> to compare.</param>
    /// <param name="right">The second <see cref="ProcessExitConfiguration" /> to compare.</param>
    /// <returns><c>true</c> if both instances are equal; otherwise, <c>false</c>.</returns>
    /// <remarks>
    ///     Returns <see langword="false" /> when either operand is <see langword="null" />,
    ///     including when both operands are <see langword="null" />; unlike the
    ///     <c>==</c> operator, which treats two null references as equal.
    /// </remarks>
    public static bool Equals(ProcessExitConfiguration? left,
        ProcessExitConfiguration? right)
    {
        if (left is null || right is null)
            return false;

        return left.Equals(right);
    }

    /// <summary>
    ///     Determines whether two <see cref="ProcessExitConfiguration" /> instances are equal.
    /// </summary>
    /// <param name="left">The first <see cref="ProcessExitConfiguration" /> to compare.</param>
    /// <param name="right">The second <see cref="ProcessExitConfiguration" /> to compare.</param>
    /// <returns><c>true</c> if both instances are equal; otherwise, <c>false</c>.</returns>
    public static bool operator ==(ProcessExitConfiguration? left,
        ProcessExitConfiguration? right) => left is null ? right is null : left.Equals(right);

    /// <summary>
    ///     Determines whether two <see cref="ProcessExitConfiguration" /> instances are not equal.
    /// </summary>
    /// <param name="left">The first <see cref="ProcessExitConfiguration" /> to compare.</param>
    /// <param name="right">The second <see cref="ProcessExitConfiguration" /> to compare.</param>
    /// <returns><c>true</c> if both instances are not equal; otherwise, <c>false</c>.</returns>
    public static bool operator !=(ProcessExitConfiguration? left,
        ProcessExitConfiguration? right) => !(left == right);
}