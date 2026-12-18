/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.Text;

using CliInvoke.Core.Configuration;

namespace CliInvoke.Core.Builders;

/// <summary>
///     Advanced builder interface for creating <see cref="ProcessConfiguration"/> instances.
///     Use this builder when you need argument escaping via <see cref="ConfigureArguments(Action{ArgumentsSpec})"/>,
///     user credential configuration via <see cref="ConfigureUserCredential(Action{UserCredentialSpec})"/>,
///     or resource policy configuration via <see cref="ConfigureProcessResourcePolicy(Action{ProcessResourcePolicySpec})"/>.
///     For all other cases, prefer direct init construction of <see cref="ProcessConfiguration"/>.
/// </summary>
public interface IProcessConfigurationBuilder
{
    /// <summary>
    ///     Sets the arguments to pass to the executable as a pre-tokenised argument list: each
    ///     entry becomes one <see cref="ProcessConfiguration.ArgumentList"/> entry, delivered
    ///     verbatim to the target. Empty-string entries are preserved, and a non-empty argument
    ///     list takes precedence over <see cref="ProcessConfiguration.Arguments"/>. Use
    ///     <see cref="SetArguments(string)"/> for raw command-line text and
    ///     <see cref="ConfigureArguments(Action{ArgumentsSpec})"/> for escaping.
    /// </summary>
    /// <param name="arguments">
    ///     The individual arguments to pass to the executable. A null list or a null entry is
    ///     rejected with an <see cref="ArgumentNullException"/>.
    /// </param>
    /// <param name="escapeArguments">
    ///     Retained for source compatibility; ignored when the entries are captured as an
    ///     argument list (no escaping is applied to verbatim entries).
    /// </param>
    /// <returns>The new IProcessConfigurationBuilder object with the specified arguments.</returns>
    IProcessConfigurationBuilder SetArguments(IEnumerable<string> arguments, bool escapeArguments = true);

    /// <summary>
    ///     Sets the arguments to pass to the executable from a single raw command-line string.
    ///     The input is treated as ready-to-use command-line text and is stored verbatim, without
    ///     any additional quoting or escaping. Use <see cref="SetArguments(IEnumerable{string}, bool)"/>
    ///     to pass individual argument tokens verbatim, and
    ///     <see cref="ConfigureArguments(Action{ArgumentsSpec})"/> when escaping is required.
    /// </summary>
    /// <param name="arguments">The raw command-line text to pass to the executable.</param>
    /// <returns>The new IProcessConfigurationBuilder object with the specified arguments.</returns>
    IProcessConfigurationBuilder SetArguments(string arguments);

    /// <summary>
    ///     Sets a pre-tokenised argument list. When non-empty, the control adapter emits these via
    ///     <see cref="System.Diagnostics.ProcessStartInfo.ArgumentList"/> instead of the single
    ///     <see cref="ProcessConfiguration.Arguments"/> string, so the operating-system command-line
    ///     parser passes each entry to the child process unmodified. <b>If both
    ///     <see cref="ProcessConfiguration.Arguments"/> and the argument list are set, the argument
    ///     list takes precedence.</b> This is the safe path for shell wrappers (PowerShell / cmd),
    ///     whose own parser would otherwise re-interpret a single re-tokenised
    ///     <see cref="ProcessConfiguration.Arguments"/> string, a command-injection vector.
    /// </summary>
    /// <param name="argumentList">The pre-tokenised argument list.</param>
    /// <returns>The new IProcessConfigurationBuilder with the updated argument list.</returns>
    IProcessConfigurationBuilder SetArgumentList(IReadOnlyList<string>? argumentList);

    /// <summary>
    ///     Configures the argument spec used to build the Process' argument list.
    /// </summary>
    /// <param name="configureArguments">The action that populates the <see cref="ArgumentsSpec" />.</param>
    /// <returns>The builder with the updated argument spec.</returns>
    IProcessConfigurationBuilder ConfigureArguments(Action<ArgumentsSpec> configureArguments);
    
    /// <summary>
    ///     Sets the Target File Path of the Process Executable.
    /// </summary>
    /// <param name="targetFilePath">The target file path of the Process.</param>
    /// <returns>The ProcessConfigurationBuilder with the updated Target File Path.</returns>
    IProcessConfigurationBuilder SetTargetFilePath(string targetFilePath);
    
    /// <summary>
    ///     Configures the environment variables the Process inherits from.
    /// </summary>
    /// <param name="configure">The action that populates the <see cref="EnvironmentVariablesSpec" />.</param>
    /// <returns>The builder with the updated environment variables.</returns>
    IProcessConfigurationBuilder ConfigureEnvironmentVariables(Action<EnvironmentVariablesSpec> configure);

    /// <summary>
    ///     Enables using Administrator Privileges.
    /// </summary>
    /// <returns>The new ProcessConfigurationBuilder with the specified Administrator Privileges settings.</returns>
    IProcessConfigurationBuilder RequireAdministratorPrivileges();

    /// <summary>
    ///     Sets the working directory to be used for the Process.
    /// </summary>
    /// <param name="workingDirectoryPath">The working directory to be used.</param>
    /// <returns>The new ProcessConfigurationBuilder with the specified working directory.</returns>
    IProcessConfigurationBuilder SetWorkingDirectory(string workingDirectoryPath);

    /// <summary>
    ///     Configures the credentials the Process is executed under.
    /// </summary>
    /// <param name="configure">The action that populates the <see cref="UserCredentialSpec" />.</param>
    /// <returns>The builder with the updated user credential.</returns>
    IProcessConfigurationBuilder ConfigureUserCredential(Action<UserCredentialSpec> configure);

    /// <summary>
    ///     Sets the credentials for the Process to be executed.
    /// </summary>
    /// <param name="userCredential">The CredentialsBuilder configuration.</param>
    /// <returns>The new ProcessConfigurationBuilder with the specified Credentials.</returns>
    IProcessConfigurationBuilder SetUserCredential(UserCredential userCredential);
    
    /// <summary>
    ///     Sets the Standard Input Pipe source.
    /// </summary>
    /// <param name="source">The source to use for the Standard Input pipe.</param>
    /// <returns>The new ProcessConfigurationBuilder with the specified Standard Input pipe source.</returns>
    /// <remarks>
    ///     This member is obsolete and will be removed in CliInvoke 4.0, where standard input is
    ///     exposed exclusively as a <c>PipeSource</c> init property. Migrate with
    ///     <c>PipeSource.FromStream</c> (for example, <c>PipeSource.FromStream(streamWriter.BaseStream)</c>).
    ///     See <see href="https://github.com/alastairlundy/CliInvoke/blob/main/docs/adr/0004-standard-input-supersede.md">ADR 0004</see>.
    /// </remarks>
    [Obsolete("SetStandardInputPipe is superseded by the PipeSource stdin property and will be removed in CliInvoke 4.0. Migrate with PipeSource.FromStream, for example PipeSource.FromStream(streamWriter.BaseStream). See ADR 0004.", DiagnosticId = "CLIINV0001")]
    IProcessConfigurationBuilder SetStandardInputPipe(StreamWriter source);

    /// <summary>
    ///     Sets whether the Process' standard output and error streams are redirected.
    /// </summary>
    /// <param name="outputRedirection">Whether the Process' output streams should be redirected.</param>
    /// <returns>The builder with the updated output redirection setting.</returns>
    IProcessConfigurationBuilder SetOutputRedirection(
        bool outputRedirection);

    /// <summary>
    ///     Configures the resource policy applied to the Process after it starts.
    /// </summary>
    /// <param name="processResourcePolicy">The action that populates the <see cref="ProcessResourcePolicySpec" />.</param>
    /// <returns>The builder with the updated resource policy.</returns>
    IProcessConfigurationBuilder ConfigureProcessResourcePolicy(Action<ProcessResourcePolicySpec> processResourcePolicy);

    /// <summary>
    ///     Sets the Process Resource Policy to be used for this Process.
    /// </summary>
    /// <param name="processResourcePolicy">The process resource policy to use.</param>
    /// <returns>The new ProcessConfigurationBuilder with the specified Process Resource Policy.</returns>
    IProcessConfigurationBuilder SetProcessResourcePolicy(ProcessResourcePolicy processResourcePolicy);
    
    /// <summary>
    ///     Enables or disables Process execution via Shell Execution.
    /// </summary>
    /// <param name="useShellExecution">Whether to enable or disable shell execution.</param>
    /// <returns>The new ProcessConfigurationBuilder with the specified shell execution behaviour.</returns>
    IProcessConfigurationBuilder UseShellExecution(bool useShellExecution);

    /// <summary>
    ///     Enables or disables Window creation for the wrapped executable.
    /// </summary>
    /// <param name="enableWindowCreation">
    ///     Whether to enable or disable window creation for the wrapped
    ///     executable.
    /// </param>
    /// <returns>The new ProcessConfigurationBuilder with the specified window creation behaviour.</returns>
    IProcessConfigurationBuilder EnableWindowCreation(bool enableWindowCreation);

#if NET11_0
    /// <summary>
    ///     Connects the child's standard input, output, and error to the null device.
    ///     net11.0 only; calling it on net10.0 fails to compile.
    /// </summary>
    /// <param name="nullStandardHandles">
    ///     Whether to connect the three standard handles to the null device.
    /// </param>
    /// <returns>The same builder instance.</returns>
    /// <remarks>
    ///     <see cref="Build"/> throws <see cref="ArgumentException"/> when combined with
    ///     output redirection, redirected or supplied standard input, or shell execution.
    ///     The default implementation returns the builder unchanged for
    ///     <see langword="false" /> and throws <see cref="NotSupportedException" /> for
    ///     <see langword="true" />. Implementations that do not override this member
    ///     still compile against the net11.0 interface.
    /// </remarks>
    /// <exception cref="NotSupportedException">
    ///     Thrown by the default implementation when
    ///     <paramref name="nullStandardHandles" /> is <see langword="true" />.
    /// </exception>
    IProcessConfigurationBuilder SetNullStandardHandles(bool nullStandardHandles)
    {
        if (nullStandardHandles)
        {
            throw new NotSupportedException(
                "This IProcessConfigurationBuilder implementation does not support null standard handles.");
        }

        return this;
    }
#endif

    /// <summary>
    ///     Sets the encodings used for the standard input, output, and error streams.
    /// </summary>
    /// <param name="standardInputEncoding">
    ///     The encoding for standard input. Kept unchanged when null; the initial
    ///     encoding is <see cref="Encoding.Default"/>.
    /// </param>
    /// <param name="standardOutputEncoding">
    ///     The encoding for standard output. Kept unchanged when null; the initial
    ///     encoding is <see cref="Encoding.Default"/>.
    /// </param>
    /// <param name="standardErrorEncoding">
    ///     The encoding for standard error. Kept unchanged when null; the initial
    ///     encoding is <see cref="Encoding.Default"/>.
    /// </param>
    /// <returns>The same builder instance, with the specified stream encodings set.</returns>
    IProcessConfigurationBuilder SetEncoding(Encoding? standardInputEncoding = null, Encoding? standardOutputEncoding = null,
        Encoding? standardErrorEncoding = null);

    /// <summary>
    ///     Builds the Process configuration with the configured parameters.
    /// </summary>
    /// <returns>The newly configured Process configuration.</returns>
    ProcessConfiguration Build();

    /// <summary>
    ///     Configures whether the standard input of the process should be redirected.
    /// </summary>
    /// <param name="redirectStandardInput">
    ///     A value indicating whether standard input redirection is
    ///     enabled.
    /// </param>
    /// <returns>An instance of <see cref="IProcessConfigurationBuilder" /> with the updated configuration.</returns>
    IProcessConfigurationBuilder RedirectStandardInput(bool redirectStandardInput);
}