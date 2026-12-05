/*
    CliInvoke Specializations
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

namespace CliInvoke.Specializations.Middleware;

/// <summary>
///     The PowerShell runner switch set shared by <see cref="PowerShellMiddleware"/> and
///     <see cref="DefaultShellMiddleware"/> so both wrap PowerShell identically.
///     <c>-NoProfile</c> keeps profile scripts (which can prompt for input or block) out of the
///     invocation, and <c>-NonInteractive</c> keeps PowerShell from waiting for input it will
///     never receive.
/// </summary>
/// <remarks>
///     Held outside <see cref="PowerShellMiddleware"/> so it stays readable from unannotated
///     call sites without triggering CA1416: the middleware classes carry
///     <see cref="SupportedOSPlatformAttribute"/> annotations that flow onto their members.
/// </remarks>
internal static class ShellRunnerArgs
{
    internal const string Args = "-NoProfile -NonInteractive -Command";
}
