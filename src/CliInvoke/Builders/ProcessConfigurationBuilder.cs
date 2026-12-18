/*
    CliInvoke

    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.

     Method signatures and field declarations from CliWrap licensed under the MIT License except where considered Copyright Fair Use by law.
     See THIRD_PARTY_NOTICES.txt for a full copy of the MIT LICENSE.
 */

using System.Text;

using CliInvoke.Core.Configuration;

namespace CliInvoke.Builders;

/// <summary>
///     Advanced builder for creating <see cref="ProcessConfiguration"/> instances.
///     Use this builder when you need argument escaping via <see cref="ConfigureArguments(Action{ArgumentsSpec})"/>,
///     user credential configuration via <see cref="ConfigureUserCredential(Action{UserCredentialSpec})"/>,
///     or resource policy configuration via <see cref="ConfigureProcessResourcePolicy(Action{ProcessResourcePolicySpec})"/>.
///     For all other cases, prefer direct init construction of <see cref="ProcessConfiguration"/>.
/// </summary>
public sealed class ProcessConfigurationBuilder : IProcessConfigurationBuilder, IDisposable
{
    private string _targetFilePath;
    private bool _outputRedirection;
    
    private string _workingDirectoryPath;
    
    private bool _redirectStandardInput;
    private bool _enableWindowCreation;
    private bool _useShellExecution;
    private bool _requiresAdministratorPrivileges;
#if NET11_0
    private bool _nullStandardHandles;
#endif
    
    private Encoding _standardInputEncoding;
    private Encoding _standardOutputEncoding;
    private Encoding _standardErrorEncoding;

    private StreamWriter _standardInput;

    private IReadOnlyList<string>? _argumentList;

    private readonly ArgumentsSpec _argumentsSpec;
    private readonly EnvironmentVariablesSpec _environmentVariablesSpec;
    private readonly ProcessResourcePolicySpec _processResourcePolicySpec;
    private readonly UserCredentialSpec _userCredentialSpec;

    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessConfigurationBuilder" /> class,
    ///     which is used to build and configure a process.
    /// </summary>
    /// <param name="targetFilePath">The file path of the target file to be executed.</param>
    /// <param name="argumentValidationLogic">
    ///     Optional validation logic applied to each argument added to the configuration.
    ///     When omitted, a default null-check validation is used.
    /// </param>
    public ProcessConfigurationBuilder(
        string targetFilePath,
        Func<string, bool>? argumentValidationLogic = null)
    {
        _targetFilePath = targetFilePath;
        _argumentsSpec = argumentValidationLogic is not null
            ? new ArgumentsSpec(argumentValidationLogic)
            : new ArgumentsSpec();
        _environmentVariablesSpec = new EnvironmentVariablesSpec();
        _processResourcePolicySpec = new ProcessResourcePolicySpec();
        _userCredentialSpec = new UserCredentialSpec();

        _outputRedirection = false;

        _redirectStandardInput = false;
        _enableWindowCreation = false;
        _useShellExecution = false;
        _requiresAdministratorPrivileges = false;

        _standardInputEncoding = Encoding.Default;
        _standardOutputEncoding = Encoding.Default;
        _standardErrorEncoding = Encoding.Default;

        _standardInput = StreamWriter.Null;
        
        _workingDirectoryPath = Directory.GetCurrentDirectory();
    }

    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessConfigurationBuilder" /> class
    ///     pre-populated with every member value from the supplied
    ///     <paramref name="source" /> configuration. The resulting builder is the
    ///     delta surface for configuration derivation: callers apply overrides via
    ///     the public Set*/Configure methods and call <see cref="Build" /> to
    ///     produce a derived <see cref="ProcessConfiguration" />.
    /// </summary>
    /// <param name="source">The source configuration whose members seed the builder.</param>
    internal ProcessConfigurationBuilder(ProcessConfiguration source)
        : this(source.TargetFilePath)
    {
        _argumentsSpec.Clear();
        if (!string.IsNullOrEmpty(source.Arguments))
            _argumentsSpec.Add(source.Arguments, escape: false);

        _argumentList = source.ArgumentList;
        _workingDirectoryPath = source.WorkingDirectoryPath;
        _requiresAdministratorPrivileges = source.RequiresAdministrator;
        _enableWindowCreation = source.WindowCreation;
        _useShellExecution = source.UseShellExecution;
        _redirectStandardInput = source.RedirectStandardInput;
        _outputRedirection = source.OutputRedirection;
#if NET11_0
        _nullStandardHandles = source.NullStandardHandles;
#endif
        _standardInput = source.StandardInput ?? StreamWriter.Null;
        _standardInputEncoding = source.StandardInputEncoding;
        _standardOutputEncoding = source.StandardOutputEncoding;
        _standardErrorEncoding = source.StandardErrorEncoding;

        _environmentVariablesSpec.SetReadOnlyDictionary(
            source.EnvironmentVariables);

        // Public members carry platform attributes but are inert data flow; a platform guard here would silently drop caller-supplied values on other platforms.
#pragma warning disable CA1416
        ConfigureProcessResourcePolicy(spec =>
        {
            spec.SetPriorityClass(
                    source.ResourcePolicy.PriorityClass)
                .ConfigurePriorityBoost(
                    source.ResourcePolicy.EnablePriorityBoost);

            spec.SetMinWorkingSet(
                source.ResourcePolicy.MinWorkingSet);
            spec.SetMaxWorkingSet(
                source.ResourcePolicy.MaxWorkingSet);

            spec.SetProcessorAffinity(
                source.ResourcePolicy.ProcessorAffinity ??
                ProcessResourcePolicy.DefaultProcessorAffinity);
        });

        ConfigureUserCredential(spec =>
        {
            if (source.Credential.LoadUserProfile is not null)
                spec.SetUserProfileLoading(
                    (bool)source.Credential.LoadUserProfile);

            if (source.Credential.Domain is not null)
                spec.SetDomain(source.Credential.Domain);

            if (source.Credential.UserName is not null)
                spec.SetUsername(source.Credential.UserName);

            if (source.Credential.Password is not null)
                spec.SetPassword(source.Credential.Password);
        });
    }
    
    /// <summary>
    ///     Sets the process arguments as a pre-tokenised list: each entry in
    ///     <paramref name="arguments"/> becomes one entry in
    ///     <see cref="ProcessConfiguration.ArgumentList"/>, delivered verbatim to the
    ///     target. Empty-string entries are preserved and a non-empty argument list takes
    ///     precedence over <see cref="ProcessConfiguration.Arguments"/>, which is left empty.
    ///     Use <see cref="SetArguments(string)"/> for raw command-line text and
    ///     <see cref="ConfigureArguments(Action{ArgumentsSpec})"/> for escaping into a single
    ///     arguments string.
    /// </summary>
    /// <param name="arguments">
    ///     The individual arguments to pass to the executable. A null list or a null entry
    ///     is rejected.
    /// </param>
    /// <param name="escapeArguments">
    ///     Retained for source compatibility; ignored because the entries are captured
    ///     verbatim as an argument list and escaping does not apply to individual entries.
    /// </param>
    /// <returns>A reference to this builder with the added arguments, allowing method chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     Thrown if <paramref name="arguments" /> or any of its entries is null.
    /// </exception>
    public IProcessConfigurationBuilder SetArguments(
        IEnumerable<string> arguments,
        bool escapeArguments = true)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        _argumentsSpec.Clear();

        List<string> argumentsList = [.. arguments];

        foreach (string argument in argumentsList)
            ArgumentNullException.ThrowIfNull(argument, nameof(arguments));

        SetArgumentList(argumentsList);

        return this;
    }

    /// <summary>
    ///     Sets process arguments to the Process Configuration builder.
    /// </summary>
    /// <param name="arguments">The raw command-line text to be added, stored verbatim without additional quoting or escaping.</param>
    /// <returns>A reference to this builder with the added string arguments, allowing method chaining.</returns>
    /// <exception cref="ArgumentException">Thrown if <paramref name="arguments" /> is null or empty.</exception>
    public IProcessConfigurationBuilder SetArguments(string arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        _argumentsSpec.Clear();

        // A single raw string is treated as ready-to-use command-line text and is
        // not wrapped/escaped, matching the former ArgumentsBuilder behaviour.
        _argumentsSpec.Add(arguments, escape: false);

        return this;
    }

    /// <summary>
    ///     Sets a pre-tokenised argument list. When non-empty, the control adapter emits these via
    ///     <see cref="System.Diagnostics.ProcessStartInfo.ArgumentList"/> instead of the single
    ///     <see cref="ProcessConfiguration.Arguments"/> string.
    /// </summary>
    /// <param name="argumentList">The pre-tokenised argument list.</param>
    /// <returns>A reference to this builder with the updated argument list, allowing method chaining.</returns>
    public IProcessConfigurationBuilder SetArgumentList(IReadOnlyList<string>? argumentList)
    {
        _argumentList = argumentList;
        return this;
    }

    /// <summary>
    ///     Configures the process arguments using the provided configuration action.
    /// </summary>
    /// <param name="configureArguments">An action that accepts an <see cref="ArgumentsSpec" /> and is used to configure the arguments.</param>
    /// <returns>An instance of <see cref="IProcessConfigurationBuilder" /> for further configuration.</returns>
    public IProcessConfigurationBuilder ConfigureArguments(Action<ArgumentsSpec> configureArguments)
    {
        configureArguments.Invoke(_argumentsSpec);

        return this;
    }

    /// <summary>
    ///     Sets the target file path for the process configuration.
    /// </summary>
    /// <param name="targetFilePath">The file path where the process configuration will be saved.</param>
    /// <returns>A reference to this builder with the updated target file path, allowing method chaining.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown if the <paramref name="targetFilePath" /> is null or
    ///     empty.
    /// </exception>
    public IProcessConfigurationBuilder SetTargetFilePath(string targetFilePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetFilePath);
        
        _targetFilePath = targetFilePath;

        return this;
    }

    /// <summary>
    /// Configures the environment variables for the process using the provided configuration action.
    /// </summary>
    /// <param name="configureEnvironmentVariables">An action that accepts an <see cref="EnvironmentVariablesSpec" /> and is used to configure the environment variables.</param>
    /// <returns>An instance of <see cref="IProcessConfigurationBuilder" /> for further configuration.</returns>
    public IProcessConfigurationBuilder ConfigureEnvironmentVariables(
        Action<EnvironmentVariablesSpec> configureEnvironmentVariables)
    {
        configureEnvironmentVariables.Invoke(_environmentVariablesSpec);

        return this;
    }

    /// <summary>
    ///     Configures the process to run with administrator privileges.
    /// </summary>
    /// <returns>
    ///     A reference to this builder with the updated administrator privileges,
    ///     allowing method chaining.
    /// </returns>
    public IProcessConfigurationBuilder RequireAdministratorPrivileges()
    {
        _requiresAdministratorPrivileges = true;

        return this;
    }

    /// <summary>
    ///     Sets the working directory path for the process configuration.
    /// </summary>
    /// <param name="workingDirectoryPath">The file system path where the process will be executed.</param>
    /// <returns>A reference to this builder, allowing method chaining.</returns>
    public IProcessConfigurationBuilder SetWorkingDirectory(string workingDirectoryPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(workingDirectoryPath);

        _workingDirectoryPath = workingDirectoryPath;

        return this;
    }

    /// <summary>
    ///     Configures the process to use a user credential.
    /// </summary>
    /// <param name="credential">The user credential to be used for authentication.</param>
    /// <returns>A reference to this builder with an updated user credential, allowing method chaining.</returns>
    [SupportedOSPlatform("windows")]
    [UnsupportedOSPlatform("macos")]
    [UnsupportedOSPlatform("linux")]
    [UnsupportedOSPlatform("freebsd")]
    [UnsupportedOSPlatform("android")]
    public IProcessConfigurationBuilder SetUserCredential(UserCredential credential)
    {
        return ConfigureUserCredential(spec =>
        {
            if(credential.LoadUserProfile is not null)
                spec.SetUserProfileLoading((bool)credential.LoadUserProfile);
            
            if(credential.Domain is not null)
                spec.SetDomain(credential.Domain);
            
            if(credential.UserName is not null)
                spec.SetUsername(credential.UserName);
            
            if(credential.Password is not null)
                spec.SetPassword(credential.Password);
        });
    }

    /// <summary>
    ///     Sets the credentials for the Command to be executed.
    /// </summary>
    /// <param name="configureCredential">The CredentialsBuilder configuration.</param>
    /// <returns>The new CommandBuilder with the specified Credentials.</returns>
    /// <remarks>
    ///     Credentials are only supported with the Process class on Windows. This is a limitation of
    ///     .NET's Process class.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="configureCredential" /> is null.</exception>
    [SupportedOSPlatform("windows")]
    [UnsupportedOSPlatform("macos")]
    [UnsupportedOSPlatform("linux")]
    [UnsupportedOSPlatform("freebsd")]
    [UnsupportedOSPlatform("android")]
    public IProcessConfigurationBuilder ConfigureUserCredential(Action<UserCredentialSpec> configureCredential)
    {
        ArgumentNullException.ThrowIfNull(configureCredential);

        configureCredential.Invoke(_userCredentialSpec);

        return this;
    }

    /// <summary>
    ///     Configures whether the standard input of the process should be redirected.
    /// </summary>
    /// <param name="redirectStandardInput">
    ///     A value indicating whether standard input redirection is
    ///     enabled.
    /// </param>
    /// <returns>An instance of <see cref="IProcessConfigurationBuilder" /> with the updated configuration.</returns>
    public IProcessConfigurationBuilder RedirectStandardInput(bool redirectStandardInput)
    {
        _redirectStandardInput = redirectStandardInput;

        return this;
    }

    /// <summary>
    ///     Sets the Standard Input Pipe source.
    /// </summary>
    /// <param name="source">The source to use for the Standard Input pipe.</param>
    /// <returns>The new ProcessConfigurationBuilder with the specified Standard Input pipe source.</returns>
    /// <remarks>
    ///     Using Shell Execution whilst also Redirecting Standard Input will throw an Exception.
    ///     This is a known issue with the System Process class.
    ///     <para>
    ///         This member is obsolete and will be removed in CliInvoke 4.0, where standard input is
    ///         exposed exclusively as a <c>PipeSource</c> init property. Migrate with
    ///         <c>PipeSource.FromStream</c> (for example, <c>PipeSource.FromStream(streamWriter.BaseStream)</c>).
    ///         See <see href="https://github.com/alastairlundy/CliInvoke/blob/main/docs/adr/0004-standard-input-supersede.md">ADR 0004</see>.
    ///     </para>
    /// </remarks>
    /// <seealso
    ///     href="https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandardinput" />
    [Obsolete("SetStandardInputPipe is superseded by the PipeSource stdin property and will be removed in CliInvoke 4.0. Migrate with PipeSource.FromStream, for example PipeSource.FromStream(streamWriter.BaseStream). See ADR 0004.", DiagnosticId = "CLIINV0001")]
    public IProcessConfigurationBuilder SetStandardInputPipe(StreamWriter source)
    {
        ArgumentNullException.ThrowIfNull(source);

        _standardInput = source;

        return this;
    }

    /// <summary>
    ///     Sets whether the Process' standard output and error streams are redirected.
    /// </summary>
    /// <param name="outputRedirection">Whether the Process' output streams should be redirected.</param>
    /// <returns>The builder with the updated output redirection setting.</returns>
    public IProcessConfigurationBuilder SetOutputRedirection(bool outputRedirection)
    {
        _outputRedirection = outputRedirection;
        
        return this;
    }

    /// <summary>
    ///     Sets the policy for managing process resources.
    /// </summary>
    /// <param name="configureResourcePolicy">The policy that determines how the process resource is managed.</param>
    /// <returns>
    ///     A reference to this builder with the updated Process Resource Policy,
    ///     allowing method chaining.
    /// </returns>
    public IProcessConfigurationBuilder ConfigureProcessResourcePolicy(
        Action<ProcessResourcePolicySpec> configureResourcePolicy)
    {
        ArgumentNullException.ThrowIfNull(configureResourcePolicy);

        configureResourcePolicy.Invoke(_processResourcePolicySpec);

        return this;
    }

    /// <summary>
    /// Configures the resource policy for the process, adjusting settings such as
    /// priority class, priority boost, working set, and processor affinity.
    /// </summary>
    /// <param name="processResourcePolicy">
    /// An instance of <see cref="ProcessResourcePolicy" /> that specifies the configuration
    /// details of the process's resource utilisation.
    /// </param>
    /// <returns>
    /// The current instance of <see cref="IProcessConfigurationBuilder" /> with the updated
    /// resource policy configuration.
    /// </returns>
    public IProcessConfigurationBuilder SetProcessResourcePolicy(
        ProcessResourcePolicy processResourcePolicy)
    {
        return ConfigureProcessResourcePolicy(spec =>
        {
            spec.SetPriorityClass(processResourcePolicy.PriorityClass)
                .ConfigurePriorityBoost(processResourcePolicy.EnablePriorityBoost);

            if (OperatingSystem.IsWindows() || OperatingSystem.IsFreeBSD() ||
                OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
            {
                spec.SetMinWorkingSet(processResourcePolicy.MinWorkingSet);
                spec.SetMaxWorkingSet(processResourcePolicy.MaxWorkingSet);
            }
            
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
            {
                spec.SetProcessorAffinity(processResourcePolicy.ProcessorAffinity ?? ProcessResourcePolicy.DefaultProcessorAffinity);
            }
        });
    }

    /// <summary>
    ///     Configures whether shell execution should be used for the process.
    /// </summary>
    /// <param name="useShellExecution">True to use shell execution, false otherwise.</param>
    /// <returns>The same builder instance, with output redirection configured.</returns>
    /// <remarks>
    ///     Using Shell Execution whilst also Redirecting Standard Input will throw an Exception.
    ///     This is a known issue with the System Process class.
    /// </remarks>
    /// <seealso
    ///     href="https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandardinput" />
    public IProcessConfigurationBuilder UseShellExecution(bool useShellExecution)
    {
        _useShellExecution = useShellExecution;
        return this;
    }

    /// <summary>
    ///     Configures the process builder to enable or disable window creation.
    /// </summary>
    /// <param name="enableWindowCreation">
    ///     A boolean indicating whether to enable or disable window
    ///     creation.
    /// </param>
    /// <returns>The same builder instance, with window creation enabled or disabled.</returns>
    public IProcessConfigurationBuilder EnableWindowCreation(bool enableWindowCreation)
    {
        _enableWindowCreation = enableWindowCreation;
        return this;
    }

#if NET11_0
    /// <summary>
    ///     Connects the child's standard input, output, and error to the null device.
    ///     net11.0 only.
    /// </summary>
    /// <param name="nullStandardHandles">
    ///     Whether to connect the three standard handles to the null device.
    /// </param>
    /// <returns>The same builder instance.</returns>
    /// <remarks>
    ///     <see cref="Build"/> throws <see cref="ArgumentException"/> when combined with
    ///     output redirection, redirected or supplied standard input, or shell execution.
    /// </remarks>
    public IProcessConfigurationBuilder SetNullStandardHandles(bool nullStandardHandles)
    {
        _nullStandardHandles = nullStandardHandles;
        return this;
    }
#endif

    /// <summary>
    ///     Configures the process builder to use specific encoding schemes for standard input, output, and
    ///     error streams.
    /// </summary>
    /// <param name="standardInputEncoding">
    ///     The encoding scheme to use for standard input.
    ///     Uses the Default Encoding if null.
    /// </param>
    /// <param name="standardOutputEncoding">
    ///     The encoding scheme to use for standard output.
    ///     Uses the Default Encoding if null.
    /// </param>
    /// <param name="standardErrorEncoding">
    ///     The encoding scheme to use for standard error.
    ///     Uses the Default Encoding if null.
    /// </param>
    /// <returns>The same builder instance, with stream encodings set.</returns>
    public IProcessConfigurationBuilder SetEncoding(Encoding? standardInputEncoding = null,
        Encoding? standardOutputEncoding = null, Encoding? standardErrorEncoding = null)
    {
        if(standardInputEncoding is not null)
            _standardInputEncoding = standardInputEncoding;
        
        if(standardOutputEncoding is not null)
            _standardOutputEncoding = standardOutputEncoding;
        
        if(standardErrorEncoding is not null)
            _standardErrorEncoding = standardErrorEncoding;

        return this;
    }

    /// <summary>
    ///     Builds and returns a ProcessConfiguration object with the specified properties.
    /// </summary>
    /// <returns>The configured ProcessConfiguration object.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown if shell execution is enabled while standard input is redirected.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     On net11.0, thrown if the null standard-handle option contradicts output
    ///     redirection, redirected or supplied standard input, or shell execution.
    /// </exception>
    [Pure]
    public ProcessConfiguration Build()
    {
        if (_useShellExecution && (_redirectStandardInput || _standardInput != StreamWriter.Null))
            throw new InvalidOperationException(
                "Using shell execution whilst also redirecting standard input is not supported.");

        string arguments = _argumentsSpec.Build();
        
        IReadOnlyDictionary<string, string?> environmentVariables = _environmentVariablesSpec.Build();
        
        ProcessResourcePolicy resourcePolicy = _processResourcePolicySpec.Build();
        UserCredential credential = _userCredentialSpec.Build();

        ProcessConfiguration configuration = new()
        {
            TargetFilePath = _targetFilePath,
            Arguments = arguments,
            RedirectStandardInput = _redirectStandardInput,
            OutputRedirection = _outputRedirection,
            WorkingDirectoryPath = _workingDirectoryPath,
            RequiresAdministrator = _requiresAdministratorPrivileges,
            EnvironmentVariables = environmentVariables,
            Credential = credential,
            StandardInput = _standardInput,
            StandardInputEncoding = _standardInputEncoding,
            StandardOutputEncoding = _standardOutputEncoding,
            StandardErrorEncoding = _standardErrorEncoding,
            ResourcePolicy = resourcePolicy,
            WindowCreation = _enableWindowCreation,
            UseShellExecution = _useShellExecution,
#if NET11_0
            NullStandardHandles = _nullStandardHandles,
#endif
            ArgumentList = _argumentList ?? [],
        };

        return configuration;
    }
    
    /// <inheritdoc/>
    public void Dispose()
    {
        _userCredentialSpec.Dispose();
    }
}