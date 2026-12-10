/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using CliInvoke.Core.Processes;
using CliInvoke.Processes;

namespace CliInvoke.Factories;

/// <summary>
///     Creates <see cref="ExternalProcess"/> instances from a <see cref="ProcessConfiguration"/>.
/// </summary>
/// <remarks>
///     The factory passes <see cref="ProcessConfiguration.WorkingDirectoryPath"/> to the
///     resolver as the base directory for the single-level fallback. PATH lookup still runs
///     first. Custom resolvers that do not override
///     <see cref="IFilePathResolver.ResolveFilePath(string, string?)"/> keep their existing
///     behaviour through the interface's default implementation.
/// </remarks>
public class ExternalProcessFactory : IExternalProcessFactory
{
    private readonly IFilePathResolver _filePathResolver;

    /// <summary>
    ///     Initialises a new instance of the <see cref="ExternalProcessFactory"/> class
    ///     and allocates a default <see cref="FilePathResolver"/> internally. This
    ///     constructor performs an implicit <see cref="FilePathResolver"/> allocation;
    ///     callers that need a custom resolver should use the
    ///     <see cref="ExternalProcessFactory(IFilePathResolver)"/> overload instead.
    /// </summary>
    public ExternalProcessFactory()
    {
        _filePathResolver = new FilePathResolver();
    }

    /// <summary>
    ///     Initialises a new instance of the <see cref="ExternalProcessFactory" /> class
    ///     that resolves target file paths with the specified resolver.
    /// </summary>
    /// <param name="filePathResolver">The resolver used to locate target file paths.</param>
    public ExternalProcessFactory(IFilePathResolver filePathResolver)
    {
        _filePathResolver = filePathResolver;
    }

    /// <summary>
    ///     Creates a new instance of the <see cref="ExternalProcess" /> class.
    /// </summary>
    /// <param name="configuration">The configuration for the external process.</param>
    /// <returns>An <see cref="IExternalProcess" /> instance representing the created external process.</returns>
    [Pure]
    public IExternalProcess CreateExternalProcess(ProcessConfiguration configuration) 
        => CreateExternalProcess(configuration, ProcessExitConfiguration.CreateGraceful());

    /// <summary>
    ///     Creates a new instance of the <see cref="ExternalProcess" /> class.
    /// </summary>
    /// <param name="configuration">The configuration for the external process.</param>
    /// <param name="exitConfiguration">
    ///     The process exit configuration details for configuring process exit
    ///     behaviour.
    /// </param>
    /// <returns>An <see cref="IExternalProcess" /> instance representing the created external process.</returns>
    [Pure]
    public IExternalProcess CreateExternalProcess(ProcessConfiguration configuration,
        ProcessExitConfiguration exitConfiguration)
    {
        // The adapter passes the configured working directory to the resolver's fallback.
        // A bare target name can then resolve from that directory.
        IFilePathResolver resolver = new WorkingDirectoryFilePathResolver(
            _filePathResolver, configuration.WorkingDirectoryPath);

        return new ExternalProcess(resolver, configuration, exitConfiguration);
    }

    /// <summary>
    ///     Adapts a resolver so the configuration's working directory is used as the base
    ///     directory for the single-level directory fallback.
    /// </summary>
    private sealed class WorkingDirectoryFilePathResolver : IFilePathResolver
    {
        private readonly IFilePathResolver _inner;
        private readonly string _baseDirectory;

        public WorkingDirectoryFilePathResolver(IFilePathResolver inner, string baseDirectory)
        {
            _inner = inner;
            _baseDirectory = baseDirectory;
        }

        /// <inheritdoc />
        public FileInfo ResolveFilePath(string filePathToResolve)
            => _inner.ResolveFilePath(filePathToResolve, _baseDirectory);

        /// <inheritdoc />
        public bool TryResolveFilePath(string filePathToResolve, out FileInfo? resolvedFilePath)
            => _inner.TryResolveFilePath(filePathToResolve, out resolvedFilePath);
    }
}