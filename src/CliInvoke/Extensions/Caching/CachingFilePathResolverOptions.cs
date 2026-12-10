/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using Microsoft.Extensions.Caching.Memory;

namespace CliInvoke.Extensions.Caching;

/// <summary>
///     Configuration options for the cached file-path resolver.
/// </summary>
/// <remarks>
///     Customise caching behaviour through the <c>configure</c> callback overload of
///     <c>UseCachingFilePathResolver</c>: the registration creates its own instance,
///     applies the callback to it, and passes the result to the resolver. An instance
///     registered in the dependency injection container is never read. When no
///     customisation is applied, the values of <see cref="Default"/> are used.
/// </remarks>
public sealed class CachingFilePathResolverOptions
{
    /// <summary>
    ///     Gets a new default options instance (SizeLimit = 512,
    ///     AbsoluteExpirationRelativeToNow = 5 minutes).
    /// </summary>
    /// <remarks>
    ///     Each access returns a fresh instance with the defaults documented here. Mutating that
    ///     instance does not change later defaults. Use the <c>configure</c> callback on
    ///     <c>UseCachingFilePathResolver</c> to customise the options, or set the properties on
    ///     an instance you construct.
    /// </remarks>
    public static CachingFilePathResolverOptions Default => new();

    /// <summary>
    ///     Gets or sets the suggested maximum number of entries for the shared cache
    ///     (applied to <c>MemoryCacheOptions.SizeLimit</c>).
    /// </summary>
    /// <remarks>
    ///     The default is 512. Set this property on an instance you construct or in the
    ///     <c>configure</c> callback passed to <c>UseCachingFilePathResolver</c>.
    /// </remarks>
    public int SizeLimit { get; set; } = 512;

    /// <summary>
    ///     Gets or sets the absolute expiration applied to cached resolved paths relative to now.
    /// </summary>
    /// <remarks>
    ///     The default is 5 minutes. Set this property on an instance you construct or in the
    ///     <c>configure</c> callback passed to <c>UseCachingFilePathResolver</c>.
    /// </remarks>
    public TimeSpan AbsoluteExpirationRelativeToNow { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     Gets or sets an optional callback invoked when a cached entry is evicted, used as the
    ///     invalidation hook.
    /// </summary>
    /// <remarks>
    ///     No callback is registered by default. Set this property on an instance you construct or
    ///     in the <c>configure</c> callback passed to <c>UseCachingFilePathResolver</c>.
    ///     Matches the delegate accepted by <c>MemoryCacheEntryOptions.RegisterPostEvictionCallback</c>,
    ///     so the resolver can forward it directly to the cache.
    /// </remarks>
    public PostEvictionDelegate? PostEvictionCallback { get; set; }
}
