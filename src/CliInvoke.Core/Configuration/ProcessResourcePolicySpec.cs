/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System.Diagnostics;

namespace CliInvoke.Core.Configuration;

/// <summary>
///     A sealed configuration seam for constructing process resource policies,
///     replacing the former ProcessResourcePolicyBuilder / IProcessResourcePolicyBuilder pair.
/// </summary>
public sealed class ProcessResourcePolicySpec
{
    private nint? _processorAffinity;
    private nint? _minWorkingSet;
    private nint? _maxWorkingSet;
    private ProcessPriorityClass _priorityClass;
    private bool _enablePriorityBoost;

    /// <summary>
    ///     Instantiates the <see cref="ProcessResourcePolicySpec" /> with default values.
    /// </summary>
    public ProcessResourcePolicySpec()
    {
        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        _processorAffinity = ProcessResourcePolicy.Default.ProcessorAffinity;
#pragma warning restore CA1416

        _minWorkingSet = null;
        _maxWorkingSet = null;
        _priorityClass = ProcessPriorityClass.Normal;
        _enablePriorityBoost = false;
    }

    /// <summary>
    ///     Configures the processor affinity for the process resource policy.
    /// </summary>
    /// <param name="processorAffinity">The processor affinity to be used.</param>
    /// <returns>The current <see cref="ProcessResourcePolicySpec" /> instance.</returns>
    /// <remarks>Process objects only support Processor Affinity on Windows and Linux operating systems.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown if processor affinity is less than 1 (no processor selected) or greater than the
    ///     maximum valid bitmask for the available processors.
    /// </exception>
    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("linux")]
    public ProcessResourcePolicySpec SetProcessorAffinity(nint processorAffinity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(processorAffinity, 1);

        nint maxAffinityMask = Environment.ProcessorCount >= (nint.Size * 8) - 1
            ? nint.MaxValue
            : ((nint)1 << Environment.ProcessorCount) - 1;

        ArgumentOutOfRangeException.ThrowIfGreaterThan(processorAffinity, maxAffinityMask);

        _processorAffinity = processorAffinity;

        return this;
    }

    /// <summary>
    ///     Sets the minimum working set size for the process resource policy.
    /// </summary>
    /// <param name="minWorkingSet">The minimum working set to be used, or <c>null</c> to leave it unset.</param>
    /// <returns>The current <see cref="ProcessResourcePolicySpec" /> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown if <paramref name="minWorkingSet" /> is negative or exceeds the configured maximum working set.
    /// </exception>
    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("macos")]
    [SupportedOSPlatform("maccatalyst")]
    [SupportedOSPlatform("freebsd")]
    public ProcessResourcePolicySpec SetMinWorkingSet(nint? minWorkingSet)
    {
        if (minWorkingSet is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(minWorkingSet.Value,
                nameof(minWorkingSet));

            if (_maxWorkingSet is not null)
                ArgumentOutOfRangeException.ThrowIfGreaterThan(minWorkingSet.Value,
                    _maxWorkingSet.Value, nameof(minWorkingSet));
        }

        _minWorkingSet = minWorkingSet;

        return this;
    }

    /// <summary>
    ///     Sets the maximum working set size for the process resource policy.
    /// </summary>
    /// <param name="maxWorkingSet">The maximum working set to be used, or null to leave it unset.</param>
    /// <returns>The current <see cref="ProcessResourcePolicySpec" /> instance.</returns>
    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("macos")]
    [SupportedOSPlatform("maccatalyst")]
    [SupportedOSPlatform("freebsd")]
    public ProcessResourcePolicySpec SetMaxWorkingSet(nint? maxWorkingSet)
    {
        if (maxWorkingSet is not null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(maxWorkingSet.Value,
                nameof(maxWorkingSet));
            ArgumentOutOfRangeException.ThrowIfZero(maxWorkingSet.Value,
                nameof(maxWorkingSet));

            if (_minWorkingSet is not null)
                ArgumentOutOfRangeException.ThrowIfLessThan(maxWorkingSet.Value,
                    _minWorkingSet.Value, nameof(maxWorkingSet));
        }

        _maxWorkingSet = maxWorkingSet;

        return this;
    }

    /// <summary>
    ///     Configures the process priority class for the process resource policy.
    /// </summary>
    /// <param name="processPriorityClass">The process priority class to be used.</param>
    /// <returns>The current <see cref="ProcessResourcePolicySpec" /> instance.</returns>
    public ProcessResourcePolicySpec SetPriorityClass(
        ProcessPriorityClass processPriorityClass)
    {
        _priorityClass = processPriorityClass;

        return this;
    }

    /// <summary>
    ///     Configures the priority boost behaviour for the process resource policy.
    /// </summary>
    /// <param name="enablePriorityBoost">The priority boost behaviour to be used.</param>
    /// <returns>The current <see cref="ProcessResourcePolicySpec" /> instance.</returns>
    public ProcessResourcePolicySpec ConfigurePriorityBoost(bool enablePriorityBoost)
    {
        _enablePriorityBoost = enablePriorityBoost;

        return this;
    }

    /// <summary>
    ///     Builds the configured <see cref="ProcessResourcePolicy" />.
    /// </summary>
    /// <returns>The configured <see cref="ProcessResourcePolicy" />.</returns>
    public ProcessResourcePolicy Build() =>
        new(_processorAffinity, _minWorkingSet,
            _maxWorkingSet, _priorityClass, _enablePriorityBoost);
}
