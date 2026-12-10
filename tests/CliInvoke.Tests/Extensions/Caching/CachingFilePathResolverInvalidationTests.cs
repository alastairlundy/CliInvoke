/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Extensions.Caching;
using Microsoft.Extensions.Caching.Memory;

namespace CliInvoke.Tests.Extensions.Caching;

[NotInParallel]
public class CachingFilePathResolverInvalidationTests
{
    [Test]
    public async Task ResolveFilePath_PathChange_InvalidatesCachedEntry()
    {
        string originalPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string firstFile = typeof(CachingFilePathResolver).Assembly.Location;
        string secondFile = typeof(CachingFilePathResolverInvalidationTests).Assembly.Location;

        try
        {
            SwitchingFakeResolver inner = new(firstFile);
            using MemoryCache cache = new(new MemoryCacheOptions());
            CachingFilePathResolver resolver = new(inner, cache);

            Environment.SetEnvironmentVariable("PATH", $"path-a-{Guid.NewGuid():N}");

            FileInfo first = resolver.ResolveFilePath("tool");

            await Assert.That(first.FullName).IsEqualTo(new FileInfo(firstFile).FullName);

            // The new PATH value changes the key. A stale key would return the first
            // file, since that file still exists on disk.
            inner.ResolvedPath = secondFile;
            Environment.SetEnvironmentVariable("PATH", $"path-b-{Guid.NewGuid():N}");

            FileInfo second = resolver.ResolveFilePath("tool");

            await Assert.That(second.FullName).IsEqualTo(new FileInfo(secondFile).FullName);
            await Assert.That(inner.ResolveCount).IsEqualTo(2);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    [Test]
    public async Task ResolveFilePath_BaseDirectoryChange_InvalidatesCachedEntry()
    {
        string firstFile = typeof(CachingFilePathResolver).Assembly.Location;
        string secondFile = typeof(CachingFilePathResolverInvalidationTests).Assembly.Location;

        SwitchingFakeResolver inner = new(firstFile);
        using MemoryCache cache = new(new MemoryCacheOptions());
        CachingFilePathResolver resolver = new(inner, cache);

        string firstBase = Path.Combine(Path.GetTempPath(), "cliinvoke-first-base");
        string secondBase = Path.Combine(Path.GetTempPath(), "cliinvoke-second-base");

        FileInfo first = resolver.ResolveFilePath("tool", firstBase);

        await Assert.That(first.FullName).IsEqualTo(new FileInfo(firstFile).FullName);
        await Assert.That(inner.LastBaseDirectory).IsEqualTo(firstBase);

        inner.ResolvedPath = secondFile;

        FileInfo second = resolver.ResolveFilePath("tool", secondBase);

        await Assert.That(second.FullName).IsEqualTo(new FileInfo(secondFile).FullName);
        await Assert.That(inner.LastBaseDirectory).IsEqualTo(secondBase);
        await Assert.That(inner.ResolveCount).IsEqualTo(2);
    }

    private sealed class SwitchingFakeResolver : IFilePathResolver
    {
        private string _resolvedPath;

        public SwitchingFakeResolver(string resolvedPath)
        {
            _resolvedPath = resolvedPath;
        }

        public string ResolvedPath
        {
            get => _resolvedPath;
            set => _resolvedPath = value;
        }

        public int ResolveCount { get; private set; }

        public string? LastBaseDirectory { get; private set; }

        public FileInfo ResolveFilePath(string filePathToResolve)
            => ResolveFilePath(filePathToResolve, null);

        public FileInfo ResolveFilePath(string filePathToResolve, string? baseDirectory)
        {
            ResolveCount++;
            LastBaseDirectory = baseDirectory;
            return new FileInfo(_resolvedPath);
        }

        public bool TryResolveFilePath(string filePathToResolve, out FileInfo? resolvedFilePath)
        {
            resolvedFilePath = new FileInfo(_resolvedPath);
            return true;
        }
    }
}
