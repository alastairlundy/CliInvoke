/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.Linq;
using System.Text;

using CliInvoke.Internal.IO;

namespace CliInvoke;

/// <summary>
/// The default implementation of <see cref="IFilePathResolver"/>. It searches PATH
/// first, then runs a single-level, non-recursive search of the inferred base
/// directory or of an explicitly supplied one (see GLOSSARY.md Design Decision 1).
/// </summary>
public class FilePathResolver : IFilePathResolver
{
    /// <summary>
    /// Resolves a file path by checking if the file path exists or if it's a directory,
    /// inferring the fallback directory from the host environment.
    /// </summary>
    /// <param name="filePathToResolve">The file path to resolve.</param>
    /// <returns>The resolved file path if successful, otherwise throws a FileNotFoundException.</returns>
    /// <exception cref="FileNotFoundException">Thrown if the file path does not exist or cannot be located.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if run on an unsupported platform.</exception>
    /// <remarks>
    /// Equivalent to <see cref="ResolveFilePath(string, string?)"/> with a
    /// <see langword="null"/> base directory. Rooted (absolute) paths are not searched
    /// in PATH or the directory fallback; they are returned only when the file exists,
    /// and otherwise raise the same <see cref="FileNotFoundException" /> that the
    /// fallback strategies use.
    /// </remarks>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    public FileInfo ResolveFilePath(string filePathToResolve)
        => ResolveFilePath(filePathToResolve, null);

    /// <summary>
    /// Resolves a file path, using <paramref name="baseDirectory"/> as the base of the
    /// single-level directory fallback when one is supplied.
    /// </summary>
    /// <param name="filePathToResolve">The file path to resolve.</param>
    /// <param name="baseDirectory">
    /// The base directory for the directory fallback, or <see langword="null"/> to infer
    /// it from the file path and the current working directory.
    /// </param>
    /// <returns>The resolved file path if successful, otherwise throws a FileNotFoundException.</returns>
    /// <exception cref="FileNotFoundException">
    /// Thrown if the file path does not exist or cannot be located, including when a relative
    /// path names a directory that does not exist.
    /// </exception>
    /// <exception cref="PlatformNotSupportedException">Thrown if run on an unsupported platform.</exception>
    /// <remarks>
    /// PATH is always searched first; <paramref name="baseDirectory"/> only affects the
    /// fallback that follows (see GLOSSARY.md Design Decision 1). Rooted (absolute)
    /// paths bypass both strategies and are returned only when the file exists.
    /// </remarks>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    public FileInfo ResolveFilePath(string filePathToResolve, string? baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePathToResolve);

        if (Path.IsPathRooted(filePathToResolve))
        {
            FileInfo rootedFile = new(filePathToResolve);

            if (rootedFile.Exists)
                return rootedFile;

            throw new FileNotFoundException(
                Resources.Exceptions_FileNotFound.Replace(
                    "{file}",
                    filePathToResolve));
        }

        bool resolveFromPath = ResolveFromPathEnvironmentVariable(filePathToResolve, out FileInfo? filePath);

        if (filePath is not null && resolveFromPath)
        {
            return filePath;
        }

        return baseDirectory is null
            ? LocateFileFromDirectory(filePathToResolve)
            : LocateFileFromDirectory(filePathToResolve, baseDirectory);
    }

    /// <summary>
    /// Attempts to resolve a file path by delegating to <see cref="ResolveFilePath(string)"/>,
    /// swallowing any exception that escapes and reporting failure via the return value.
    /// </summary>
    /// <param name="filePathToResolve">The file path to resolve.</param>
    /// <param name="resolvedFilePath">When this method returns, contains the resolved <see cref="FileInfo"/> on success; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the file path was resolved successfully; otherwise, <see langword="false"/>.</returns>
    /// <remarks>
    /// This wrapper follows the .NET <c>Try*</c> convention: it catches <see cref="Exception"/>
    /// (not just <see cref="FileNotFoundException"/>) and never propagates an exception upward.
    /// On failure the underlying exception is discarded and <paramref name="resolvedFilePath"/>
    /// is set to <see langword="null"/>; callers that need the failure cause should use
    /// <see cref="ResolveFilePath(string)"/> instead.
    /// </remarks>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    public bool TryResolveFilePath(string filePathToResolve, out FileInfo? resolvedFilePath)
    {
        try
        {
            resolvedFilePath = ResolveFilePath(filePathToResolve);
            return true;
        }
        catch (Exception)
        {
            resolvedFilePath = null;
            return false;
        }
    }

    /// <summary>
    /// Enumerates the directories listed in the PATH environment variable.
    /// </summary>
    /// <returns>
    /// An <see cref="IEnumerable{T}"/> of directory paths, or <see langword="null"/>
    /// when the PATH variable is not set.
    /// </returns>
    protected virtual IEnumerable<string>? EnumeratePathDirectories()
        => PathEnvironmentVariable.EnumerateDirectories();

    /// <summary>
    /// Attempts to resolve <paramref name="filePathToResolve"/> by looking it up in the
    /// directories listed in the PATH environment variable.
    /// </summary>
    /// <param name="filePathToResolve">The file path to resolve.</param>
    /// <param name="resolvedFilePath">When this method returns, contains the resolved <see cref="FileInfo"/> on success; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if a match was found in PATH; otherwise, <see langword="false"/>.</returns>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    protected virtual bool ResolveFromPathEnvironmentVariable(string filePathToResolve,
        out FileInfo? resolvedFilePath)
    {
        if (filePathToResolve.Contains(Path.DirectorySeparatorChar)
            || filePathToResolve.Contains(Path.AltDirectorySeparatorChar))
        {
            bool fileExists =  File.Exists(filePathToResolve);

            resolvedFilePath = fileExists ? new FileInfo(filePathToResolve) : null;
            return fileExists;
        }

        string[] pathExtensions = GetPathFileExtensions();
        IEnumerable<string>? pathContents = EnumeratePathDirectories();

        if(pathContents is null)
        {
            resolvedFilePath = null;
            return false;
        }

        bool fileHasExtension = Path.GetExtension(filePathToResolve) != string.Empty;
        string fileName = Path.GetFileName(filePathToResolve);

        bool lookForExtension = !fileHasExtension && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ||
                                                      OperatingSystem.IsMacCatalyst());

        foreach (string pathEntry in pathContents)
        {
            if (lookForExtension)
            {
                foreach (string pathExtension in pathExtensions)
                {
                    string filePath =
                        Path.Combine(pathEntry, $"{fileName}{pathExtension}");

                    if (File.Exists(filePath))
                    {
                        resolvedFilePath = new FileInfo(filePath);
                        return true;
                    }
                }
            }
            else
            {
                string filePath = Path.Combine(pathEntry, fileName);

                if (File.Exists(filePath))
                {
                    resolvedFilePath = new FileInfo(filePath);
                    return true;
                }
            }
        }

        resolvedFilePath = null;
        return false;
    }

    /// <summary>
    /// Locates <paramref name="filePathToResolve"/> by searching the inferred base directory
    /// (single level, non-recursive), or the current working directory when no directory can
    /// be inferred from the path.
    /// </summary>
    /// <param name="filePathToResolve">The file path to resolve.</param>
    /// <returns>The located <see cref="FileInfo"/>.</returns>
    /// <exception cref="FileNotFoundException">Thrown when no matching file is found.</exception>
    /// <remarks>
    /// Equivalent to <see cref="LocateFileFromDirectory(string, string?)"/> with a
    /// <see langword="null"/> base directory.
    /// </remarks>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    protected virtual FileInfo LocateFileFromDirectory(string filePathToResolve)
        => LocateFileFromDirectory(filePathToResolve, null);

    /// <summary>
    /// Locates <paramref name="filePathToResolve"/> by searching <paramref name="baseDirectory"/>
    /// when one is supplied, otherwise the inferred base directory (single level, non-recursive),
    /// or the current working directory when no directory can be inferred from the path.
    /// </summary>
    /// <param name="filePathToResolve">The file path to resolve.</param>
    /// <param name="baseDirectory">
    /// The base directory for the fallback search, or <see langword="null"/> to infer it from
    /// the path and the current working directory.
    /// </param>
    /// <returns>The located <see cref="FileInfo"/>.</returns>
    /// <exception cref="FileNotFoundException">
    /// Thrown when no matching file is found, or when the directory to search does not exist.
    /// </exception>
    /// <remarks>
    /// A relative directory component in <paramref name="filePathToResolve"/> is combined with
    /// <paramref name="baseDirectory"/> when one is supplied; a bare filename searches
    /// <paramref name="baseDirectory"/> itself. Without a base directory the directory is
    /// inferred from the path itself, falling back to the current working directory.
    /// The enumeration is always single-level and non-recursive, matching by filename with
    /// <c>OrdinalIgnoreCase</c> on Windows and <c>Ordinal</c> on Unix-like systems.
    /// </remarks>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    protected virtual FileInfo LocateFileFromDirectory(string filePathToResolve, string? baseDirectory)
    {
        string fileName = Path.GetFileName(filePathToResolve);

        string directoryPath;

        if (baseDirectory is not null)
        {
            string relativeDirectory = Path.GetDirectoryName(filePathToResolve) ?? string.Empty;

            directoryPath = relativeDirectory.Length == 0
                ? baseDirectory
                : Path.Combine(baseDirectory, relativeDirectory);
        }
        else
        {
            int index = filePathToResolve.LastIndexOf(fileName, StringComparison.OrdinalIgnoreCase);

            try
            {
                directoryPath = Path.GetDirectoryName(filePathToResolve) ?? filePathToResolve.Remove(index, fileName.Length);
            }
            catch (Exception)
            {
                // Directory inference can throw when the filename is absent from the path
                // or when the fallback string operation fails. Use the current working
                // directory in that case.
                directoryPath = string.Empty;
            }

            if (directoryPath.Length == 0)
            {
                directoryPath = Environment.CurrentDirectory;
            }
        }

        FileInfo? file;

        try
        {
            DirectoryInfo directory = new(directoryPath);

            // Enumerate only the immediate directory. Recursion would match files in
            // unrelated subdirectories.
            file = directory.EnumerateFiles("*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    MatchCasing = OperatingSystem.IsWindows() ? MatchCasing.CaseInsensitive : MatchCasing.CaseSensitive,
                    RecurseSubdirectories = false,
                })
                .Select(f =>
                {
                    if (OperatingSystem.IsWindows())
                    {
                        string extension = Path.GetExtension(f.FullName);

                        int extensionIndex = f.FullName.LastIndexOf(extension, StringComparison.Ordinal);

                        if (extensionIndex != -1)
                        {
                            StringBuilder sb = new(f.FullName);

                            for (int i = 0; i < extension.Length; i++)
                            {
                                sb[extensionIndex + i] = char.ToLowerInvariant(extension[i]);
                            }
                            
                            f = new FileInfo(sb.ToString());
                        }
                    }

                    return f;
                })
                .FirstOrDefault(f => OperatingSystem.IsWindows()
                    ? f.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase)
                    : f.Name.Equals(fileName, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or PathTooLongException)
        {
            // A relative target such as "nodir/tool.exe" can name a directory that does
            // not exist. DirectoryInfo.EnumerateFiles then throws
            // DirectoryNotFoundException. Convert it to the FileNotFoundException
            // documented on ResolveFilePath.
            throw new FileNotFoundException(
                Resources.Exceptions_FileNotFound.Replace(
                    "{file}",
                    filePathToResolve,
                    StringComparison.OrdinalIgnoreCase),
                ex);
        }

        if (file is null || !new FileInfo(file.FullName).Exists ) 
            throw new FileNotFoundException(
                Resources.Exceptions_FileNotFound.Replace("{file}", filePathToResolve, StringComparison.OrdinalIgnoreCase));
        
        return new FileInfo(file.FullName);
    }

    /// <summary>
    /// Returns the file extensions listed in the PATHEXT environment variable, lowercased
    /// in a single pass before being returned.
    /// </summary>
    /// <returns>A new <see cref="string"/> array containing the lowercased file extensions.</returns>
    /// <remarks>
    /// Subclasses receive a freshly allocated array in which every character has been
    /// converted to its lowercase form. The returned array is safe to mutate without
    /// affecting the underlying PATHEXT environment variable.
    /// </remarks>
    protected virtual string[] GetPathFileExtensions()
    {
        string[] extensions = [.. PathEnvironmentVariable.EnumerateFileExtensions()];

        for (int i = 0; i < extensions.Length; i++)
        {
            extensions[i] = extensions[i].ToLowerInvariant();
        }

        return extensions;
    }
}