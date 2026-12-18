/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.ComponentModel;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

using CliInvoke.Processes.Internal.Cancellation;

namespace CliInvoke.Processes.Internal.ControlAdapters;

internal abstract class BaseProcessControlAdapter
{
    internal abstract void ResumeProcess(Process process);
   
    internal abstract void SuspendProcess(Process process);

    internal abstract void SetResourcePolicy(ProcessWrapper process,
        ProcessResourcePolicy? resourcePolicy);
    internal abstract void SetUserCredential(Process process, UserCredential credential);

    /// <summary>
    ///     Applies one resource-policy setter, swallowing only the benign exit-race exception
    ///     (Windows ERROR_ACCESS_DENIED 5, Unix ESRCH 3) when the child reports exited.
    ///     Failures on a live child surface.
    /// </summary>
    /// <param name="process">The child the policy applies to.</param>
    /// <param name="apply">The setter to invoke.</param>
    internal static void ApplyPolicySetting(ProcessWrapper process, Action apply)
    {
        try
        {
            apply();
        }
        catch (Win32Exception exception) when (IsBenignResourcePolicyExitRace(process, exception))
        {
        }
    }

    /// <summary>
    ///     Matches the benign error code and the child's exit status. A live child never
    ///     matches, so genuine access failures surface.
    /// </summary>
    private static bool IsBenignResourcePolicyExitRace(
        ProcessWrapper process, Win32Exception exception)
    {
        int benignErrorCode = OperatingSystem.IsWindows()
            ? 5  // ERROR_ACCESS_DENIED
            : 3; // ESRCH

        return exception.NativeErrorCode == benignErrorCode && TerminationHasBegun(process);
    }

    /// <summary>
    ///     Reads the child's exit status instead of waiting on the handle, so the verdict is
    ///     deterministic. A disposed handle counts as gone. STILL_ACTIVE (259) as a real exit
    ///     code is misclassified as live, so the exception surfaces (fail-loud).
    /// </summary>
    private static bool TerminationHasBegun(ProcessWrapper process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception)
        {
            // Disposed or invalid handle: gone.
            return true;
        }
    }

    /// <summary>
    ///     Resolves the POSIX signal that terminated a process from its exit code, using the
    ///     best-effort <c>ExitCode &gt; 128</c> heuristic. Returns <c>null</c> on platforms where
    ///     signals are not represented this way.
    /// </summary>
    internal abstract PosixSignal? GetTerminatingSignal(int exitCode);

    /// <summary>
    ///     Converts a raw native POSIX signal number (e.g. <c>WTERMSIG</c>, or the <c>n</c> of a
    ///     <c>128 + n</c> exit code) to the corresponding <see cref="PosixSignal"/> member, using the
    ///     current platform's signal numbering. Returns <c>null</c> on platforms without POSIX
    ///     signal numbering and for numbers no <see cref="PosixSignal"/> member represents (SIGKILL,
    ///     and signals the BCL enum does not model, resolve to <c>null</c> by contract).
    /// </summary>
    internal virtual PosixSignal? MapNativeSignalNumber(int signalNumber) => null;

    /// <summary>
    ///     Builds and assigns the <see cref="ProcessStartInfo"/> for a child from the
    ///     configuration. Tokenized arguments are delivered through
    ///     <see cref="ProcessStartInfo.ArgumentList"/> and the raw string through
    ///     <see cref="ProcessStartInfo.Arguments"/>.
    /// </summary>
    /// <param name="process">The wrapper whose start info is replaced.</param>
    /// <param name="processConfiguration">The configuration to translate.</param>
    /// <exception cref="ArgumentException">
    ///     A tokenized argument for a cmd.exe or batch target contains a character cmd.exe
    ///     parses itself.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     <see cref="ProcessConfiguration.UseShellExecution"/> is set with a non-empty
    ///     <see cref="ProcessConfiguration.ArgumentList"/> and no
    ///     <see cref="ProcessConfiguration.Arguments"/> value. The runtime ignores
    ///     <see cref="ProcessStartInfo.ArgumentList"/> under shell execution and would start
    ///     the shell with no command.
    /// </exception>
    internal virtual void ApplyConfiguration(ProcessWrapper process, ProcessConfiguration processConfiguration)
    {
        ArgumentException.ThrowIfNullOrEmpty(processConfiguration.TargetFilePath,
            nameof(processConfiguration));

        // The runtime builds a shell-executed command line from Arguments alone. A tokenized
        // shell-wrapping command would launch an empty shell, and re-serialising the list would
        // reintroduce the quoting hazards the list form exists to avoid. Refuse the shape.
        if (processConfiguration.UseShellExecution
            && processConfiguration.ArgumentList.Count > 0
            && string.IsNullOrEmpty(processConfiguration.Arguments))
        {
            throw new InvalidOperationException(
                "UseShellExecute ignores ProcessStartInfo.ArgumentList, so this invocation " +
                "would run the shell with no command; pass the command as Arguments when " +
                "UseShellExecution is set, or leave UseShellExecution false to deliver " +
                "the ArgumentList verbatim.");
        }

        // Tokenized argument lists are checked before a child is started when the target parses its own command line.
        // The raw preformatted Arguments string is left to the caller, who owns its quoting and composition.
        if (processConfiguration.ArgumentList.Count > 0
            && CmdCompositionArgumentValidator.IsCmdOrBatchTarget(processConfiguration.TargetFilePath))
        {
            CmdCompositionArgumentValidator.Validate(
                processConfiguration.ArgumentList,
                nameof(ProcessConfiguration.ArgumentList));
        }

        ProcessStartInfo processStartInfo = new()
        {
            FileName = processConfiguration.TargetFilePath,
            Arguments = string.IsNullOrEmpty(processConfiguration.Arguments)
                ? string.Empty : processConfiguration.Arguments,
            WorkingDirectory = processConfiguration.WorkingDirectoryPath,
            UseShellExecute = processConfiguration.UseShellExecution,
            CreateNoWindow = !processConfiguration.WindowCreation,
            RedirectStandardInput =
                processConfiguration.StandardInput is not null
                && processConfiguration.RedirectStandardInput,
            RedirectStandardOutput =  processConfiguration.OutputRedirection,
            RedirectStandardError = processConfiguration.OutputRedirection,
        };

#if NET11_0
        SafeFileHandle? nullInputHandle = null;
        SafeFileHandle? nullOutputHandle = null;
        SafeFileHandle? nullErrorHandle = null;

        if (processConfiguration.NullStandardHandles)
        {
            // Construction rejects contradictory settings, so the redirect flags stay false
            // here, as the BCL requires when explicit standard handles are supplied.
            // Each start opens its own handles; the wrapper closes them after the child starts.
            // A failure part-way through acquisition releases the handles already opened,
            // because no wrapper reaches the caller to dispose them.
            try
            {
                nullInputHandle = File.OpenNullHandle();
                processStartInfo.StandardInputHandle = nullInputHandle;
                nullOutputHandle = File.OpenNullHandle();
                processStartInfo.StandardOutputHandle = nullOutputHandle;
                nullErrorHandle = File.OpenNullHandle();
                processStartInfo.StandardErrorHandle = nullErrorHandle;
            }
            catch
            {
                nullInputHandle?.Dispose();
                nullOutputHandle?.Dispose();
                nullErrorHandle?.Dispose();
                throw;
            }
        }
#endif

        // Assign the assembled ProcessStartInfo before applying the mutations below.
        // RequireRunningAsAdmin, SetUserCredential, and SetEnvironmentVariables mutate
        // process.StartInfo in place, so they must run after this assignment to land on
        // the instance that will actually be used to start the process. Mutating before
        // the assignment silently drops environment variables, credentials, and the
        // admin verb. Assigning here also transfers the null standard handles to
        // the wrapper. If construction fails after this point, the wrapper
        // constructor calls DisposeStandardHandles and releases them.
        process.StartInfo = processStartInfo;

        // When a verbatim argument list is supplied (shell wrappers), emit it via ArgumentList so the OS command-line parser
        // passes each entry to the child unmodified. This prevents the double-parse command-injection vector where a
        // single re-tokenised Arguments string is re-interpreted by the wrapped shell. The read-only ArgumentList is the canonical source.
        IReadOnlyList<string> effectiveArgumentList = processConfiguration.ArgumentList;

        if (effectiveArgumentList.Count > 0)
        {
            processStartInfo.Arguments = string.Empty;
            foreach (string arg in effectiveArgumentList)
                processStartInfo.ArgumentList.Add(arg);
        }

        if (processStartInfo.RedirectStandardInput)
            processStartInfo.StandardInputEncoding = processConfiguration.StandardInputEncoding;

        if (processStartInfo.RedirectStandardOutput)
            processStartInfo.StandardOutputEncoding =
                processConfiguration.StandardOutputEncoding;

        if (processStartInfo.RedirectStandardError)
            processStartInfo.StandardErrorEncoding = processConfiguration.StandardErrorEncoding;

        if (processConfiguration.RequiresAdministrator)
            RequireRunningAsAdmin(process);

        SetUserCredential(process, processConfiguration.Credential);

        if (processConfiguration.EnvironmentVariables.Count > 0)
            SetEnvironmentVariables(process, processConfiguration.EnvironmentVariables);
    }

    /// <summary>
    ///     Validates the assembled command-line length against the Windows
    ///     <c>CreateProcess</c> limit of approximately 32,767 characters.
    /// </summary>
    /// <remarks>
    ///     Must be called after <see cref="ProcessStartInfo.FileName"/> has been set to the
    ///     <em>resolved</em> executable path. A short <c>TargetFilePath</c> such as
    ///     <c>"dotnet.exe"</c> can resolve via PATH lookup to a much longer absolute path,
    ///     so validating the unresolved name would under-measure the real command line.
    ///     <para>
    ///     The calculation mirrors the command line the .NET runtime actually serializes for
    ///     <c>CreateProcess</c> when <see cref="ProcessStartInfo.UseShellExecute"/> is
    ///     <see langword="false"/> : the instance name is wrapped in quotes unless it is already fully
    ///     quoted (<see cref="ProcessStartInfo.FileName"/> + 2 chars, after trimming), each
    ///     <see cref="ProcessStartInfo.ArgumentList"/> entry is measured using the runtime's
    ///     argument quoting rules (quotes, escaped quotes, and doubled
    ///     backslash runs) separated by single spaces, and a verbatim
    ///     <see cref="ProcessStartInfo.Arguments"/> string is measured after one leading
    ///     separator. Skipped when <see cref="ProcessStartInfo.UseShellExecute"/> is
    ///     <see langword="true"/>, where the <c>CreateProcess</c> limit does not apply the same way.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Thrown when the measured command-line length is equal to or greater than the Windows limit.
    /// </exception>
    internal static void ValidateCommandLineLength(ProcessStartInfo processStartInfo)
    {
        if (processStartInfo.UseShellExecute)
            return;

        const int windowsCommandLineLengthLimit = 32_767;

        int totalLength = GetQuotedFileNameLength(processStartInfo.FileName);

        IReadOnlyList<string> argumentList = processStartInfo.ArgumentList;
        if (argumentList.Count > 0)
        {
            for (int i = 0; i < argumentList.Count; i++)
            {
                if (i > 0)
                    totalLength += 1;
                totalLength += GetSerializedArgumentLength(argumentList[i]);
            }
        }
        else if (!string.IsNullOrEmpty(processStartInfo.Arguments))
        {
            totalLength += 1;
            totalLength += processStartInfo.Arguments.Length;
        }

        if (totalLength >= windowsCommandLineLengthLimit)
        {
            throw new ArgumentException(
                string.Format(Resources.Exceptions_Windows_CommandLineLength_TooLong, processStartInfo.FileName, totalLength, windowsCommandLineLengthLimit),
                nameof(processStartInfo));
        }
    }

    /// <summary>
    ///     Measures how the .NET runtime serializes <see cref="ProcessStartInfo"/> into the
    ///     <c>lpCommandLine</c> string passed to <c>CreateProcess</c>: the trimmed
    ///     <see cref="ProcessStartInfo.FileName"/> wrapped in opening and closing quotes,
    ///     unless it already starts and ends with a quote.
    /// </summary>
    private static int GetQuotedFileNameLength(string fileName)
    {
        ReadOnlySpan<char> trimmed = fileName.AsSpan().Trim();
        bool alreadyFullyQuoted =
            trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"';

        int length = trimmed.Length;
        return alreadyFullyQuoted ? length : length + 2;
    }

    /// <summary>
    ///     Measures how the .NET runtime serializes a <see cref="ProcessStartInfo.ArgumentList"/> single
    ///     <see cref="ProcessStartInfo.ArgumentList"/> entry: bare when it contains no
    ///     whitespace or quotes; otherwise wrapped in quotes with quote characters escaped
    ///     as <c>\"</c> and backslash runs doubled when adjacent to a quote.
    /// </summary>
    private static int GetSerializedArgumentLength(string argument)
    {
        if (argument.Length != 0 && ContainsNoWhitespaceOrQuotes(argument))
            return argument.Length;

        int length = 2;
        int idx = 0;
        while (idx < argument.Length)
        {
            if (argument[idx] == '\\')
            {
                int backslashRun = 0;
                while (idx < argument.Length && argument[idx] == '\\')
                {
                    idx++;
                    backslashRun++;
                }

                if (idx == argument.Length)
                {
                    // Closing quote follows, so the runtime doubles the run.
                    length += backslashRun * 2;
                }
                else if (argument[idx] == '"')
                {
                    // Doubled run plus escaping backslash + escaped quote.
                    length += backslashRun * 2 + 2;
                    idx++;
                }
                else
                {
                    length += backslashRun;
                }
            }
            else
            {
                length += argument[idx] == '"' ? 2 : 1;
                idx++;
            }
        }

        return length;
    }

    private static bool ContainsNoWhitespaceOrQuotes(string value)
    {
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || c == '"')
                return false;
        }

        return true;
    }

    private void SetEnvironmentVariables(
        Process process, IReadOnlyDictionary<string, string?> environmentVariables)
    {
        if (environmentVariables.Count == 0)
            return;

        foreach (KeyValuePair<string, string?> variable in environmentVariables)
            // BCL semantics: ProcessStartInfo.Environment treats a null value as removal of
            // the variable - entries whose value is null are omitted when the child's
            // environment block is built, so the variable is absent in the child instead of
            // falling back to the value inherited from the current process.
            process.StartInfo.Environment[variable.Key] = variable.Value;
    }
   
    internal abstract void RequireRunningAsAdmin(Process process);
   
    internal abstract Task<bool> SendInterruptSignalAsync(Process process,
        CancellationReason cancellationReason, ProcessExitConfiguration exitConfiguration,
        CancellationToken cancellationToken);
}