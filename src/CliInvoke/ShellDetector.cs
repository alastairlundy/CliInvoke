/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using System.Linq;

using CliInvoke.Factories;
using CliInvoke.Internal.Versions;

namespace CliInvoke;

/// <summary>
///     Resolves the default shell on Windows, macOS, and Linux.
/// </summary>
/// <remarks>
///     Detection probes run on a dedicated middleware-free pipeline built from a fresh
///     <see cref="ProcessInvoker"/> and <see cref="ExternalProcessFactory"/>. User middleware
///     configured on the application's <see cref="IProcessInvoker"/> does not apply to those
///     probes, so truncation caps, validators, and retry policies cannot change detection.
/// </remarks>
public class ShellDetector : IShellDetector
{
    private readonly IFilePathResolver _filePathResolver;
    private readonly IProcessInvoker _probeInvoker;

    private readonly bool isUnix;

    /// <summary>
    ///     Initialises a new instance using the specified file path resolver. Detection probes
    ///     use a private invoker with no middleware.
    /// </summary>
    /// <param name="filePathResolver">The resolver used to locate shell executables.</param>
    public ShellDetector(IFilePathResolver filePathResolver)
    {
        _filePathResolver = filePathResolver;
        _probeInvoker = new ProcessInvoker(new ExternalProcessFactory());

        isUnix = OperatingSystem.IsAndroid() || OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD() ||
                 OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();
    }

    /// <summary>
    ///     Resolves the default shell asynchronously on supported operating systems.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    ///     A task representing the asynchronous operation, returning a ShellInformation object with
    ///     details about the detected shell.
    /// </returns>
    [UnsupportedOSPlatform("IOS")]
    [UnsupportedOSPlatform("tvOS")]
    [UnsupportedOSPlatform("browser")]
    public async Task<ShellInformation> ResolveDefaultShellAsync(
        CancellationToken cancellationToken)
    {
        if (isUnix)
            return await ResolveDefaultShellOnUnixAsync(cancellationToken).ConfigureAwait(false);

        if (OperatingSystem.IsWindows())
            return await ResolveDefaultShellOnWindowsAsync(cancellationToken).ConfigureAwait(false);

        throw new PlatformNotSupportedException();
    }

    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    [UnsupportedOSPlatform("browser")]
    private async Task<ShellInformation> ResolveDefaultShellOnUnixAsync(
        CancellationToken cancellationToken = default)
    {
        // Run the ps probe through a POSIX shell so "$$" expands; with UseShellExecute
        // disabled a literal "$$" is passed to ps unexpanded and resolution fails.
        ProcessConfiguration execConfiguration = new ProcessConfiguration("sh",
            "-c \"ps -p $$ -o comm=\"");

        cancellationToken.ThrowIfCancellationRequested();

        BufferedProcessResult execResult = await _probeInvoker.ExecuteBufferedAsync(
            execConfiguration, ProcessExitConfiguration.CreateGraceful(), cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        FileInfo shellExeInfo = _filePathResolver.ResolveFilePath(
            GetFirstLine(execResult.StandardOutput));

        ProcessConfiguration shellInfoProcessConfig = new ProcessConfiguration(
            shellExeInfo.FullName, "--version");

        cancellationToken.ThrowIfCancellationRequested();

        BufferedProcessResult shellInfoResult = await _probeInvoker.ExecuteBufferedAsync(
            shellInfoProcessConfig, ProcessExitConfiguration.CreateGraceful(), cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        string? versionLine = null;

        foreach (ReadOnlySpan<char> line in shellInfoResult.StandardOutput.AsSpan().EnumerateLines())
        {
            if (line.Contains("version".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
                line.IndexOfAny("0123456789".AsSpan()) >= 0)
            {
                versionLine = line.ToString();
                break;
            }
        }

        if (versionLine is null)
            throw new InvalidOperationException("No version line was found in the shell output.");

        string[] commaSplit = versionLine.Split(',');

        string shellPrettyName = commaSplit.First();

        string versionString = commaSplit.Last().Trim();

        Version shellVersion = Version.GracefulParse(versionString);

        return new ShellInformation(shellPrettyName,
            shellExeInfo, shellVersion);
    }

    [SupportedOSPlatform("windows")]
    private async Task<ShellInformation> ResolveDefaultShellOnWindowsAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            FileInfo powershell5PlusFileInfo = _filePathResolver.ResolveFilePath("pwsh.exe");

            // Invoke pwsh non-interactively so it prints its version and exits instead
            // of starting a REPL that blocks on an interactive terminal until timeout.
            ProcessConfiguration powershellConfig = new ProcessConfiguration(
                powershell5PlusFileInfo.FullName,
                "-NoProfile -NonInteractive -Command $PSVersionTable.PSVersion.ToString()");

            BufferedProcessResult result = await _probeInvoker.ExecuteBufferedAsync(
                powershellConfig,
                ProcessExitConfiguration.CreateGraceful(), cancellationToken).ConfigureAwait(false);

            string[] powershellResults =
                result.StandardOutput.Replace("v", string.Empty).Split(' ');

            string versionString = powershellResults.Last();
            versionString = versionString[..(versionString.LastIndexOf('.') + 1)];

            Version version = Version.GracefulParse(versionString);

            return new ShellInformation("pwsh", powershell5PlusFileInfo,
                version);
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException
                                   or ArgumentException)
        {
            // Expected failures: pwsh.exe not found (FileNotFoundException), pwsh output
            // doesn't contain a parseable version line (InvalidOperationException), or the
            // version text could not be parsed (ArgumentException from GracefulParse).
            // OperationCanceledException propagates naturally without falling through to cmd.
            FileInfo cmdExeInfo = _filePathResolver.ResolveFilePath("cmd.exe");

            // /c ver prints the banner version line and exits; invoking cmd without
            // arguments would start an interactive session that blocks until timeout.
            ProcessConfiguration cmdConfig = new ProcessConfiguration(
                cmdExeInfo.FullName, "/c ver");

            BufferedProcessResult result = await _probeInvoker.ExecuteBufferedAsync(cmdConfig,
                ProcessExitConfiguration.CreateGraceful(), cancellationToken).ConfigureAwait(false);

            // Parse the banner defensively (e.g. "Microsoft Windows [Version 10.0.19045.3803]")
            // without indexing assumptions that can throw IndexOutOfRangeException.
            int openBracket = result.StandardOutput.IndexOf('[');
            int closeBracket = result.StandardOutput.IndexOf(']');

            if (openBracket < 0 || closeBracket <= openBracket)
                throw new InvalidOperationException(
                    "cmd version banner output was not in the expected format.", ex);

            string versionString = result.StandardOutput[(openBracket + 1)..closeBracket];

            Version cmdVersion = Version.GracefulParse(versionString
                .Replace("Version", string.Empty)
                .Replace(" ", string.Empty));

            return new ShellInformation("cmd", cmdExeInfo, cmdVersion);
        }
    }

    /// <summary>
    ///     Returns the first line of the supplied text without allocating a full line array.
    /// </summary>
    private static string GetFirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
            return line.ToString();

        return string.Empty;
    }
}