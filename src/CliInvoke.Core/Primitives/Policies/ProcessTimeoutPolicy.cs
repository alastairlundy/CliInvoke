/*
    CliInvoke.Core
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

namespace CliInvoke.Core;

/// <summary>
///     A class that defines a Process' Timeout configuration, if any.
/// </summary>
/// <remarks>
///     <para>
///         When a timeout expires with
///         <see cref="ProcessExitBehaviour.GracefulExit" />, the graceful interrupt is
///         <b>best-effort on Windows</b>: delivering the interrupt requires attaching to
///         the child process's console, which typically fails when the caller itself is
///         running in a console window. When the console cannot be attached, no signal
///         is delivered and the child is force-terminated instead.
///     </para>
///     <para>
///         On Unix, the graceful interrupt sends SIGTERM and is genuinely graceful.
///         Under all configurations, if the process does not exit after the interrupt
///         attempt within a short grace period, it is force-terminated.
///     </para>
///     <para>
///         <see cref="TimeoutThreshold"/> must be non-negative and no greater than
///         <see cref="System.Int32.MaxValue"/> milliseconds (approximately 24.8 days). The
///         graceful-cancellation code casts the threshold's <c>TotalSeconds</c> value to
///         <see cref="System.Int32"/>. Rejecting larger values at construction keeps that cast
///         from overflowing mid-wait.
///     </para>
/// </remarks>
public class ProcessTimeoutPolicy : IEquatable<ProcessTimeoutPolicy>
{
    /// <summary>
    ///     Instantiates the <see cref="ProcessTimeoutPolicy" /> with default values.
    /// </summary>
    public ProcessTimeoutPolicy()
    {
        Enabled = true;
        TimeoutThreshold = TimeSpan.FromMinutes(2);
        TimeoutExitBehaviour = ProcessExitBehaviour.GracefulExit;
    }

    /// <summary>
    ///     Instantiates the <see cref="ProcessTimeoutPolicy" /> with default values unless specified
    ///     parameters are provided.
    /// </summary>
    /// <param name="timeoutThreshold">
    ///     The timespan to wait for the Process timeout before cancelling the
    ///     Process. Must be non-negative and no greater than <see cref="System.Int32.MaxValue"/>
    ///     milliseconds; see the type-level remarks.
    /// </param>
    /// <param name="enabled">Whether the timeout policy is enforced.</param>
    /// <param name="exitBehaviour">How the process is terminated once the threshold is exceeded.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="timeoutThreshold"/> is negative or exceeds
    ///     <see cref="System.Int32.MaxValue"/> milliseconds.
    /// </exception>
    public ProcessTimeoutPolicy(TimeSpan timeoutThreshold, bool enabled, 
        ProcessExitBehaviour exitBehaviour = ProcessExitBehaviour.GracefulExit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutThreshold.TotalMilliseconds,
            nameof(timeoutThreshold));
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutThreshold, TimeSpan.Zero);

        // The graceful-wait path casts TotalSeconds to int to compute the post-interrupt grace
        // period. Reject larger values here. That keeps the cast from overflowing and keeps
        // Task.Delay from throwing mid-wait.
        if (timeoutThreshold.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(timeoutThreshold), timeoutThreshold,
                $"TimeoutThreshold must not exceed {int.MaxValue} milliseconds.");

        TimeoutThreshold = timeoutThreshold;
        Enabled = enabled;

        TimeoutExitBehaviour = exitBehaviour;
    }

    /// <summary>
    ///     Instantiates a default ProcessTimeoutPolicy which is enabled and times out after a
    ///     2-minute threshold.
    /// </summary>
    /// <remarks>
    ///     When the threshold is reached, a graceful interrupt is attempted and, if the process
    ///     does not exit within a short grace period, it is force-terminated.
    /// </remarks>
    public static ProcessTimeoutPolicy Default { get; } =
        new();

    /// <summary>
    ///     Disables waiting for Process Timeout.
    /// </summary>
    public static ProcessTimeoutPolicy None { get; } =
        new(TimeSpan.FromSeconds(0), false, ProcessExitBehaviour.WaitForExit);

    /// <summary>
    ///     The method of cancellation applied when the timeout threshold is reached.
    /// </summary>
    /// <remarks>
    ///     With <see cref="ProcessExitBehaviour.GracefulExit" />, the interrupt is
    ///     best-effort on Windows (see the type-level remarks); on Unix, SIGTERM is
    ///     delivered. If the process does not exit within a short grace period after
    ///     the interrupt attempt, it is force-terminated regardless of platform.
    /// </remarks>
    public ProcessExitBehaviour TimeoutExitBehaviour { get; }
    
    /// <summary>
    ///     The timespan after which a Process should no longer be allowed to continue waiting to exit.
    /// </summary>
    /// <remarks>
    ///     The constructors accept values from 0 through <see cref="System.Int32.MaxValue"/> milliseconds.
    ///     See the type-level remarks for the reason.
    /// </remarks>
    public TimeSpan TimeoutThreshold { get; }

    /// <summary>
    ///     Whether the timeout policy is enabled or not.
    /// </summary>
    public bool Enabled { get; }

    /// <summary>
    ///     Determines whether the current <see cref="ProcessTimeoutPolicy" /> is equal to another
    ///     <see cref="ProcessTimeoutPolicy" /> instance.
    /// </summary>
    /// <param name="other">
    ///     The <see cref="ProcessTimeoutPolicy" /> instance to compare with the current
    ///     <see cref="ProcessTimeoutPolicy" /> instance.
    /// </param>
    /// <returns>
    ///     <c>true</c> if the current <see cref="ProcessTimeoutPolicy" /> is equal to the specified
    ///     <see cref="ProcessTimeoutPolicy" /> instance; otherwise, <c>false</c>.
    /// </returns>
    public bool Equals(ProcessTimeoutPolicy? other)
    {
        if (other is null)
            return false;

        return TimeoutThreshold.Equals(other.TimeoutThreshold) &&
               Enabled == other.Enabled && TimeoutExitBehaviour == other.TimeoutExitBehaviour;
    }

    /// <summary>
    ///     Creates an instance of <see cref="ProcessTimeoutPolicy" /> using the specified timeout
    ///     threshold
    ///     and an optional cancellation mode.
    /// </summary>
    /// <param name="timeoutThreshold">
    ///     The maximum duration to wait before the process is considered timed
    ///     out. Must be non-negative and no greater than <see cref="System.Int32.MaxValue"/>
    ///     milliseconds; see the type-level remarks.
    /// </param>
    /// <param name="exitBehaviour">
    ///     The method of cancellation to apply when the timeout threshold is reached.
    ///     Defaults to <see cref="ProcessExitBehaviour.GracefulExit" />.
    /// </param>
    /// <returns>
    ///     A new instance of <see cref="ProcessTimeoutPolicy" /> configured with the specified
    ///     parameters.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="timeoutThreshold"/> is negative or exceeds
    ///     <see cref="System.Int32.MaxValue"/> milliseconds.
    /// </exception>
    /// <remarks>
    ///     If <paramref name="exitBehaviour" /> is
    ///     <see cref="ProcessExitBehaviour.GracefulExit" />, the graceful interrupt is
    ///     best-effort on Windows — a console-host caller typically cannot attach to the
    ///     child's console, no signal is delivered, and the child is force-terminated;
    ///     on Unix, SIGTERM is delivered and the exit is genuinely graceful.
    /// </remarks>
    public static ProcessTimeoutPolicy FromTimeSpan(TimeSpan timeoutThreshold,
        ProcessExitBehaviour exitBehaviour = ProcessExitBehaviour.GracefulExit)
    {
        return new ProcessTimeoutPolicy(timeoutThreshold, true, exitBehaviour);
    }

    /// <summary>
    ///     Determines whether the specified object is equal to the current
    ///     <see cref="ProcessTimeoutPolicy" /> instance.
    /// </summary>
    /// <param name="obj">
    ///     The object to compare with the current <see cref="ProcessTimeoutPolicy" />
    ///     instance.
    /// </param>
    /// <returns>
    ///     <c>true</c> if the specified object is equal to the current
    ///     <see cref="ProcessTimeoutPolicy" /> instance; otherwise, <c>false</c>.
    /// </returns>
    public override bool Equals(object? obj)
    {
        if (obj is null)
            return false;

        if (obj is ProcessTimeoutPolicy policy)
            return Equals(policy);

        return false;
    }

    /// <summary>
    ///     Returns a hash code for the current <see cref="ProcessTimeoutPolicy" /> instance.
    /// </summary>
    /// <returns>A hash code that represents the current <see cref="ProcessTimeoutPolicy" />.</returns>
    public override int GetHashCode()
    {
        return HashCode.Combine(TimeoutThreshold, Enabled, TimeoutExitBehaviour);
    }

    /// <summary>
    ///     Determines whether two <see cref="ProcessTimeoutPolicy" /> instances are equal.
    /// </summary>
    /// <param name="left">The first <see cref="ProcessTimeoutPolicy" /> instance to compare.</param>
    /// <param name="right">The second <see cref="ProcessTimeoutPolicy" /> instance to compare.</param>
    /// <returns>
    ///     <c>true</c> if the two <see cref="ProcessTimeoutPolicy" /> instances are equal; otherwise,
    ///     <c>false</c>.
    /// </returns>
    /// <remarks>
    ///     Returns <see langword="true" /> when both operands are <see langword="null" />,
    ///     and <see langword="false" /> when exactly one operand is <see langword="null" />,
    ///     following the standard reference-equality convention.
    /// </remarks>
    public static bool Equals(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        if (left is null) return right is null;

        return left.Equals(right);
    }

    /// <summary>
    ///     Determines whether two <see cref="ProcessTimeoutPolicy" /> instances are equal.
    /// </summary>
    /// <param name="left">The first <see cref="ProcessTimeoutPolicy" /> instance to compare.</param>
    /// <param name="right">The second <see cref="ProcessTimeoutPolicy" /> instance to compare.</param>
    /// <returns>
    ///     <c>true</c> if the two <see cref="ProcessTimeoutPolicy" /> instances are equal; otherwise,
    ///     <c>false</c>.
    /// </returns>
    public static bool operator ==(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        return Equals(left, right);
    }

    /// <summary>
    ///     Determines whether two <see cref="ProcessTimeoutPolicy" /> instances are not equal.
    /// </summary>
    /// <param name="left">The first policy to compare.</param>
    /// <param name="right">The second policy to compare.</param>
    /// <returns><see langword="true"/> when the policies differ; otherwise, <see langword="false"/>.</returns>
    public static bool operator !=(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        return !Equals(left, right);
    }

    /// <summary>
    ///     Defines a greater-than comparison between two <see cref="ProcessTimeoutPolicy" />
    ///     instances. Null is considered less than any non-null value.
    /// </summary>
    /// <param name="left">The left-hand operand in the comparison.</param>
    /// <param name="right">The right-hand operand in the comparison.</param>
    /// <returns>
    ///     <see langword="true" /> if the left-hand operand is greater than the right-hand
    ///     operand (a non-null policy is greater than <see langword="null" />);
    ///     <see langword="false" /> if the left is <see langword="null" /> or the left is
    ///     not greater than the right.
    /// </returns>
    public static bool operator >(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        if (left is null) return false;
        if (right is null) return true;

        return left.TimeoutThreshold > right.TimeoutThreshold;
    }

    /// <summary>
    ///     Defines a less-than comparison between two <see cref="ProcessTimeoutPolicy" />
    ///     instances. Null is considered less than any non-null value.
    /// </summary>
    /// <param name="left">The left-hand operand in the comparison.</param>
    /// <param name="right">The right-hand operand in the comparison.</param>
    /// <returns>
    ///     <see langword="true" /> if the left-hand operand is less than the right-hand
    ///     operand (<see langword="null" /> is less than any non-null policy);
    ///     <see langword="false" /> if the right is <see langword="null" /> or the left is
    ///     not less than the right.
    /// </returns>
    public static bool operator <(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        if (right is null) return false;
        if (left is null) return true;

        return left.TimeoutThreshold < right.TimeoutThreshold;
    }

    /// <summary>
    ///     Defines a greater-than-or-equal-to comparison between two
    ///     <see cref="ProcessTimeoutPolicy" /> instances. Null is considered less than any
    ///     non-null value.
    /// </summary>
    /// <param name="left">The left-hand operand in the comparison.</param>
    /// <param name="right">The right-hand operand in the comparison.</param>
    /// <returns>
    ///     <see langword="true" /> if the left-hand operand is greater than or equal to the
    ///     right-hand operand (a non-null policy is greater than or equal to
    ///     <see langword="null" />, and two null values are equal);
    ///     <see langword="false" /> if the left is <see langword="null" /> while the right
    ///     is not, or the left is less than the right.
    /// </returns>
    public static bool operator >=(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        if (left is null) return right is null;

        return left.TimeoutThreshold >= (right?.TimeoutThreshold ?? default);
    }

    /// <summary>
    ///     Defines a less-than-or-equal-to comparison between two <see cref="ProcessTimeoutPolicy" />
    ///     instances. Null is considered less than any non-null value.
    /// </summary>
    /// <param name="left">The left-hand operand in the comparison.</param>
    /// <param name="right">The right-hand operand in the comparison.</param>
    /// <returns>
    ///     <see langword="true" /> if the left-hand operand is less than or equal to the right-hand
    ///     operand (<see langword="null" /> is less than or equal to any non-null policy,
    ///     and two null values are equal);
    ///     <see langword="false" /> if the right is <see langword="null" /> while the left
    ///     is not, or the left is greater than the right.
    /// </returns>
    public static bool operator <=(ProcessTimeoutPolicy? left, ProcessTimeoutPolicy? right)
    {
        if (right is null) return left is null;

        return (left?.TimeoutThreshold ?? default) <= right.TimeoutThreshold;
    }
}