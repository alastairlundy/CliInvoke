/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.Diagnostics;

namespace CliInvoke.Core;

/// <summary>
///     A class that defines a Process' resource configuration.
/// </summary>
public class ProcessResourcePolicy : IEquatable<ProcessResourcePolicy>
{
    /// <summary>
    ///     Instantiates the <see cref="ProcessResourcePolicy" /> with default values unless specified
    ///     parameters are provided.
    /// </summary>
    /// <param name="processorAffinity">The processor affinity to be used for the Process.</param>
    /// <param name="minWorkingSet">The Minimum Working Set Size for the Process.</param>
    /// <param name="maxWorkingSet">The Maximum Working Set Size for the Process.</param>
    /// <param name="priorityClass">The priority class to assign to the Process.</param>
    /// <param name="enablePriorityBoost">
    ///     Whether to enable Priority Boost if the process window enters
    ///     focus.
    /// </param>
    public ProcessResourcePolicy(
        IntPtr? processorAffinity = null,
        nint? minWorkingSet = null,
        nint? maxWorkingSet = null,
        ProcessPriorityClass priorityClass = ProcessPriorityClass.Normal,
        bool enablePriorityBoost = false)
    {
        if (minWorkingSet is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative((nint)minWorkingSet,
                nameof(minWorkingSet));

            // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
            MinWorkingSet = minWorkingSet;
#pragma warning restore CA1416
        }

        if (maxWorkingSet is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative((nint)maxWorkingSet,
                nameof(maxWorkingSet));
            ArgumentOutOfRangeException.ThrowIfZero((nint)maxWorkingSet,
                nameof(maxWorkingSet));
        }

        if (minWorkingSet is not null && maxWorkingSet is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan((nint)maxWorkingSet,
                (nint)minWorkingSet, nameof(maxWorkingSet));
            ArgumentOutOfRangeException.ThrowIfGreaterThan((nint)minWorkingSet,
                (nint)maxWorkingSet, nameof(minWorkingSet));
        }

        if (processorAffinity is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan((nint)processorAffinity,
                0x0001, nameof(processorAffinity));
            ArgumentOutOfRangeException.ThrowIfGreaterThan((nint)processorAffinity,
                GetAllProcessorAffinityMask(), nameof(processorAffinity));
        }

        if (maxWorkingSet is not null)
        {
            // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
            MaxWorkingSet = maxWorkingSet;
#pragma warning restore CA1416
        }

        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        ProcessorAffinity = processorAffinity ??
                            GetAllProcessorAffinityMask();
#pragma warning restore CA1416

        PriorityClass = priorityClass;
        EnablePriorityBoost = enablePriorityBoost;
    }

    /// <summary>
    ///     The cores and threads to assign to the Process.
    /// </summary>
    /// <remarks>Process objects only support Processor Affinity on Windows and Linux operating systems.</remarks>
    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("linux")]
    public IntPtr? ProcessorAffinity { get; }

    /// <summary>
    ///     The priority class to assign to the Process.
    /// </summary>
    public ProcessPriorityClass PriorityClass { get; }

    /// <summary>
    ///     Whether to enable Priority Boost if/when the main window of the Process enters focus.
    /// </summary>
    public bool EnablePriorityBoost { get; }

    /// <summary>
    ///     The Minimum Working Set size to be used for the Process.
    /// </summary>
    /// <remarks>This property is not supported on Linux-based operating systems.</remarks>
    [UnsupportedOSPlatform("linux")]
    [UnsupportedOSPlatform("android")]
    public nint? MinWorkingSet { get; }

    /// <summary>
    ///     Maximum Working Set size to be used for the Process.
    /// </summary>
    /// <remarks>This property is not supported on Linux-based operating systems.</remarks>
    [UnsupportedOSPlatform("linux")]
    [UnsupportedOSPlatform("android")]
    public nint? MaxWorkingSet { get; }

    /// <summary>
    ///     Creates a ProcessResourcePolicy with a default configuration.
    /// </summary>
    public static ProcessResourcePolicy Default { get; } = new(
        GetAllProcessorAffinityMask()
    );

    /// <summary>
    ///     Computes the processor affinity mask selecting every logical processor
    ///     reported by <see cref="Environment.ProcessorCount" />:
    ///     <c>(1 &lt;&lt; ProcessorCount) - 1</c>, i.e. one bit per logical processor.
    /// </summary>
    /// <remarks>
    ///     Uses the same formula as the constructor's affinity-mask validation, and
    ///     saturates to <see cref="nint.MaxValue" /> on machines with a processor count
    ///     at or above the native integer width, where the shift would overflow.
    /// </remarks>
    private static nint GetAllProcessorAffinityMask() =>
        Environment.ProcessorCount >= (nint.Size * 8) - 1
            ? nint.MaxValue
            : ((nint)1 << Environment.ProcessorCount) - 1;

    internal static nint DefaultProcessorAffinity =>
        GetAllProcessorAffinityMask();
    
    /// <summary>
    ///     Determines whether this ProcessResourcePolicy is equal to another ProcessResourcePolicy.
    /// </summary>
    /// <param name="other">The ProcessResourcePolicy to compare against.</param>
    /// <returns>True if the both Process Resource Policies are equal; false otherwise.</returns>
    public bool Equals(ProcessResourcePolicy? other)
    {
        if (other is null)
            return false;

        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        return ProcessorAffinity == other.ProcessorAffinity
               && PriorityClass == other.PriorityClass
               && EnablePriorityBoost == other.EnablePriorityBoost
               && MinWorkingSet == other.MinWorkingSet
               && MaxWorkingSet == other.MaxWorkingSet;
#pragma warning restore CA1416
    }

    /// <summary>
    ///     Determines whether this ProcessResourcePolicy is equal to another object.
    /// </summary>
    /// <param name="obj">The object to compare against.</param>
    /// <returns>
    ///     True if the other object is a ProcessResourcePolicy and is equal to this ProcessResourcePolicy,
    ///     false otherwise.
    /// </returns>
    public override bool Equals(object? obj)
    {
        if (obj is null)
            return false;

        if (obj is ProcessResourcePolicy policy)
            return Equals(policy);

        return false;
    }

    /// <summary>
    ///     Returns the hash code for the current ProcessResourcePolicy.
    /// </summary>
    /// <returns>The hash code for the current ProcessResourcePolicy.</returns>
    public override int GetHashCode()
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        return HashCode.Combine(
            ProcessorAffinity,
            (int)PriorityClass,
            EnablePriorityBoost,
            MinWorkingSet,
            MaxWorkingSet
        );
#pragma warning restore CA1416
    }

    /// <summary>
    ///     Determines if a Process Resource Policy is equal to another Process Resource Policy.
    /// </summary>
    /// <param name="left">A Process Resource Policy to be compared.</param>
    /// <param name="right">The other  Process Resource Policy to be compared.</param>
    /// <returns>True if both  Process Resource Policies are equal to each other; false otherwise.</returns>
    /// <remarks>
    ///     Returns <see langword="true" /> when both operands are <see langword="null" />,
    ///     and <see langword="false" /> when exactly one operand is <see langword="null" />,
    ///     following the standard reference-equality convention.
    /// </remarks>
    public static bool Equals(ProcessResourcePolicy? left, ProcessResourcePolicy? right)
    {
        if (ReferenceEquals(left, right))
            return true;

        if (left is null || right is null)
            return false;

        return left.Equals(right);
    }

    /// <summary>
    ///     Determines if a Process Resource Policy is equal to another Process Resource Policy.
    /// </summary>
    /// <param name="left">A Process Resource Policy to be compared.</param>
    /// <param name="right">The other  Process Resource Policy to be compared.</param>
    /// <returns>True if both  Process Resource Policies are equal to each other; false otherwise.</returns>
    public static bool operator ==(ProcessResourcePolicy? left, ProcessResourcePolicy? right) =>
        Equals(left, right);

    /// <summary>
    ///     Determines if a Process Resource Policy is not equal to another Process Resource Policy.
    /// </summary>
    /// <param name="left">A Process Resource Policy to be compared.</param>
    /// <param name="right">The other Process Resource Policy to be compared.</param>
    /// <returns>True if both Process Resource Policies are not equal to each other; false otherwise.</returns>
    public static bool operator !=(ProcessResourcePolicy? left, ProcessResourcePolicy? right) =>
        !Equals(left, right);
}