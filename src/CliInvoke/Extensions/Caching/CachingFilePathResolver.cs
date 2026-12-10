/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using CliInvoke.Core.Internal;
using Microsoft.Extensions.Caching.Memory;

namespace CliInvoke.Extensions.Caching;

/// <summary>
///     A decorator around <see cref="IFilePathResolver"/> that caches resolved absolute
///     <see cref="FileInfo"/> paths. The cache key includes the target, the PATH value, the
///     current working directory, and an explicit base directory when one is supplied. Cache
///     misses delegate to the inner resolver, which searches PATH first.
/// </summary>
/// <remarks>
///     <para>
///         Lives in <c>CliInvoke.Extensions</c>; <c>CliInvoke.Core</c> remains free of caching concerns.
///     </para>
///     <para>
///         Path parts of the key use the OS casing rules. They are uppercased on Windows
///         and unchanged elsewhere, so two lookups that differ only by case share one
///         cache entry on Windows. The normalization is defined once in
///         <see cref="CliInvoke.Core.Internal.TargetFilePathNormalization"/>.
///     </para>
///     <para>
///         Changing PATH or the current working directory produces a new key. Entries
///         written under the old environment no longer match.
///     </para>
///     <para>
///         A benign concurrent-compute race exists: two threads resolving the same target
///         simultaneously may both call the inner resolver and write to the cache. The result is
///         idempotent and the extra work is harmless; no single-flight lock is used.
///     </para>
/// </remarks>
public sealed class CachingFilePathResolver : IFilePathResolver
{
    private readonly IFilePathResolver _inner;
    private readonly IMemoryCache _cache;
    private readonly CachingFilePathResolverOptions _options;

    /// <summary>
    ///     Initialises a new instance of the <see cref="CachingFilePathResolver"/> class.
    /// </summary>
    /// <param name="inner">The resolver delegated to on a cache miss. Must use PATH-first resolution.</param>
    /// <param name="cache">The shared memory cache (typically registered as a Singleton).</param>
    /// <param name="options">Optional caching options; defaults to <see cref="CachingFilePathResolverOptions.Default"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> or <paramref name="cache"/> is <c>null</c>.</exception>
    public CachingFilePathResolver(
        IFilePathResolver inner,
        IMemoryCache cache,
        CachingFilePathResolverOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(cache);

        _inner = inner;
        _cache = cache;
        _options = options ?? CachingFilePathResolverOptions.Default;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">Thrown when <paramref name="filePathToResolve"/> is null or whitespace.</exception>
    public FileInfo ResolveFilePath(string filePathToResolve)
        => ResolveFilePath(filePathToResolve, null);

    /// <inheritdoc />
    /// <exception cref="ArgumentException">Thrown when <paramref name="filePathToResolve"/> is null or whitespace.</exception>
    public FileInfo ResolveFilePath(string filePathToResolve, string? baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePathToResolve);

        string key = BuildCacheKey(filePathToResolve, baseDirectory);

        if (TryGetVerified(key, out FileInfo? cached) && cached is not null)
            return cached;

        FileInfo resolved = _inner.ResolveFilePath(filePathToResolve, baseDirectory);

        Cache(key, resolved.FullName);

        return resolved;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Per the Try* convention this method never throws: invalid (null or whitespace)
    ///     input, cache failures, and inner-resolver faults all resolve to
    ///     <c>false</c> with <paramref name="resolvedFilePath"/> set to <c>null</c>.
    /// </remarks>
    public bool TryResolveFilePath(string filePathToResolve, out FileInfo? resolvedFilePath)
    {
        resolvedFilePath = null;

        if (string.IsNullOrWhiteSpace(filePathToResolve))
            return false;

        try
        {
            string key = BuildCacheKey(filePathToResolve, null);

            if (TryGetVerified(key, out FileInfo? cached) && cached is not null)
            {
                resolvedFilePath = cached;
                return true;
            }

            if (_inner.TryResolveFilePath(filePathToResolve, out FileInfo? innerResolved)
                && innerResolved is not null)
            {
                Cache(key, innerResolved.FullName);
                resolvedFilePath = innerResolved;
                return true;
            }

            return false;
        }
        catch (Exception)
        {
            resolvedFilePath = null;
            return false;
        }
    }

    /// <summary>
    ///     Builds a cache key from the target, an optional base directory, PATH, and the
    ///     current working directory.
    /// </summary>
    /// <returns>A key that changes when any of those resolution inputs changes.</returns>
    private static string BuildCacheKey(string filePathToResolve, string? baseDirectory)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string currentDirectory = Environment.CurrentDirectory;

        string normalizedTarget = TargetFilePathNormalization.NormalizeCase(filePathToResolve);
        string normalizedBase = baseDirectory is null
            ? string.Empty
            : TargetFilePathNormalization.NormalizeCase(baseDirectory);
        string normalizedPath = TargetFilePathNormalization.NormalizeCase(path);
        string normalizedCurrentDirectory = TargetFilePathNormalization.NormalizeCase(currentDirectory);

        return $"{normalizedTarget}\u0000{normalizedBase}\u0000{normalizedPath}\u0000{normalizedCurrentDirectory}";
    }

    /// <summary>
    ///     Reads a cached absolute path and checks that the file still exists before returning it.
    /// </summary>
    /// <remarks>
    ///     The cache stores the absolute path string. Each hit calls
    ///     <see cref="File.Exists"/>, so a file that was deleted or replaced with a missing
    ///     path is re-resolved. The key built by
    ///     <see cref="BuildCacheKey(string, string?)"/> covers changes to PATH, the current
    ///     working directory, and an explicit base directory.
    /// </remarks>
    private bool TryGetVerified(string key, out FileInfo? verified)
    {
        verified = null;

        if (!_cache.TryGetValue(key, out string? cachedPath) || cachedPath is null)
            return false;

        if (!File.Exists(cachedPath))
            return false;

        verified = new FileInfo(cachedPath);
        return true;
    }

    private void Cache(string key, string absolutePath)
    {
        MemoryCacheEntryOptions entryOptions = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = _options.AbsoluteExpirationRelativeToNow,
            Size = 1
        };

        if (_options.PostEvictionCallback is not null)
            entryOptions.RegisterPostEvictionCallback(_options.PostEvictionCallback);

        _cache.Set(key, absolutePath, entryOptions);
    }
}