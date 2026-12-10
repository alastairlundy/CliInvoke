/*
    CliInvoke Specializations
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

namespace CliInvoke.Specializations.Middleware;

/// <summary>
///     Configuration options for <see cref="DefaultShellMiddleware"/> and <see cref="PowerShellMiddleware"/>.
/// </summary>
/// <remarks>
///     Register an instance of this type in the dependency injection container
///     to customise Shell wrapping behaviour. When no instance is registered,
///     <see cref="Default"/> is used.
/// </remarks>
public sealed class ShellMiddlewareOptions
{
    /// <summary>
    ///     Gets a new options instance with both flags set to <c>false</c>.
    /// </summary>
    /// <remarks>
    ///     Each access returns a fresh instance with the defaults documented here. Those defaults
    ///     cannot be mutated. Construct an instance with an object initializer to set either flag.
    /// </remarks>
    public static ShellMiddlewareOptions Default => new();

    /// <summary>
    ///     Gets a value indicating whether PowerShell should create a new window when launched.
    /// </summary>
    /// <remarks>
    ///     Set this property in an object initializer when constructing an instance.
    /// </remarks>
    public bool WindowCreation { get; init; }

    /// <summary>
    ///     Gets a value indicating whether to use shell execution semantics for the
    ///     wrapped process.
    /// </summary>
    /// <remarks>
    ///     Set this property in an object initializer when constructing an instance.
    /// </remarks>
    public bool UseShellExecution { get; init; }
}
