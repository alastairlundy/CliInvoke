/*
    CliInvoke.Core
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;

// ReSharper disable NonReadonlyMemberInGetHashCode

namespace CliInvoke.Core;

/// <summary>
///     A class to store Process configuration information.
/// </summary>
/// <remarks>
///     The type is directly constructible via an object initialiser, with init-only
///     properties and a required <see cref="TargetFilePath"/>. Every property defaults to
///     the value documented on the property, and init-time validation runs on
///     <see cref="TargetFilePath"/> and <see cref="WorkingDirectoryPath"/>.
///     <para>
///         Direct construction does not inherit the defaults of the constructors that take a
///         <see cref="TargetFilePath"/>. Every property here defaults to its documented value,
///         so <see cref="OutputRedirection"/> is <see langword="false" /> unless you set it.
///         Those constructors instead default their <c>outputRedirection</c> parameter to
///         <see langword="true" />.
///     </para>
/// </remarks>
public class ProcessConfiguration : IEquatable<ProcessConfiguration>
{
    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessConfiguration" /> class with
    ///     all properties taking the defaults documented on the corresponding properties.
    /// </summary>
    /// <remarks>
    ///     <see cref="TargetFilePath"/> is required and must be set via the object initialiser.
    /// </remarks>
    public ProcessConfiguration()
    {
    }

    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessConfiguration" /> class
    ///     with the target file path, arguments, and output redirection setting; all other
    ///     properties take the defaults documented on the corresponding properties.
    /// </summary>
    /// <param name="targetFilePath">The file path of the executable to be run.</param>
    /// <param name="arguments">The arguments to pass to the executable.</param>
    /// <param name="outputRedirection">Whether to redirect standard output and error.</param>
    /// <exception cref="ArgumentException">Thrown if <paramref name="targetFilePath" /> is null or empty.</exception>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="arguments" /> is null.</exception>
    [SetsRequiredMembers]
    public ProcessConfiguration(string targetFilePath, string arguments = "",
        bool outputRedirection = true)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        TargetFilePath = targetFilePath;
        Arguments = arguments;
        OutputRedirection = outputRedirection;
    }

    /// <summary>
    ///     Initialises a new instance of the <see cref="ProcessConfiguration" /> class
    ///     with the target file path, an argument list, and an output redirection setting;
    ///     all other properties take the defaults documented on the corresponding properties.
    /// </summary>
    /// <remarks>
    ///     When <paramref name="argumentList"/> is non-empty, the spawned process receives each
    ///     entry via <see cref="System.Diagnostics.ProcessStartInfo.ArgumentList"/> rather than
    ///     a single tokenised <see cref="Arguments"/> string, preventing double-parse
    ///     command-injection when a shell wrapper re-interprets the command line.
    ///     The list is captured as a snapshot; later mutations made to the caller's
    ///     original collection are not reflected in the configuration.
    /// </remarks>
    /// <param name="targetFilePath">The file path of the executable to be run.</param>
    /// <param name="argumentList">
    ///     The arguments to pass to the executable as individual list entries.
    ///     A snapshot is captured; <see langword="null" /> is rejected with
    ///     an <see cref="ArgumentNullException"/>.
    /// </param>
    /// <param name="outputRedirection">Whether to redirect standard output and error.</param>
    /// <exception cref="ArgumentException">Thrown if <paramref name="targetFilePath" /> is null or empty.</exception>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="argumentList" /> is null.</exception>
    [SetsRequiredMembers]
    public ProcessConfiguration(string targetFilePath, IEnumerable<string> argumentList,
        bool outputRedirection = true)
    {
        ArgumentNullException.ThrowIfNull(argumentList);

        IReadOnlyList<string> snapshot = [.. argumentList];

        TargetFilePath = targetFilePath;
        ArgumentList = snapshot;
        OutputRedirection = outputRedirection;
    }

    /// <summary>
    ///     Whether administrator privileges should be used when executing the Command.
    /// </summary>
    public bool RequiresAdministrator { get; init; }

    /// <summary>
    ///     The file path of the executable to be run and wrapped.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown if set to null or empty.</exception>
    /// <remarks>
    ///     Not mutated after construction; for the resolved file path, see the result.
    ///     <see cref="ProcessResult.ExecutedFilePath"/>.
    /// </remarks>
    public required string TargetFilePath
    {
        get;
        init
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            field = value;
        }
    }

    /// <summary>
    ///     The working directory path to be used when executing the Command.
    /// </summary>
    /// <remarks>
    ///     Defaults to <see cref="Directory.GetCurrentDirectory()"/> when not set.
    /// </remarks>
    /// <exception cref="DirectoryNotFoundException">Thrown if set to a directory that does not exist.</exception>
    public string WorkingDirectoryPath
    {
        get;
        init
        {
            if (!Directory.Exists(value))
                throw new DirectoryNotFoundException(string.Format(
                    Resources.Exceptions_DirectoryNotFound_WorkingDirectory, value));

            field = value;
        }
    } = Directory.GetCurrentDirectory();

    /// <summary>
    ///     The command-line arguments as a preformatted string, delivered exactly as
    ///     written. The values inside it are not kept separate: a delimiter the
    ///     consuming shell recognises (a space, on the POSIX path) splits the text.
    ///     See <c>docs/adr/0005-arguments-preformatted-string.md</c> and the README for
    ///     the full contract.
    /// </summary>
    /// <remarks>
    ///     When <see cref="ArgumentList"/> is non-empty it takes precedence and this
    ///     property is ignored.
    /// </remarks>
    public string Arguments { get; init; } = string.Empty;

    /// <summary>
    ///     An optional argument list that keeps each value separate: one entry holds one
    ///     value, and each entry is delivered to the target as exactly one argument.
    ///     See <c>docs/adr/0005-arguments-preformatted-string.md</c> and the README for
    ///     the full contract.
    /// </summary>
    /// <remarks>
    ///     When non-empty, this property takes precedence over <see cref="Arguments"/>
    ///     and <see cref="Arguments"/> is then ignored. Any supplied list is captured as
    ///     a snapshot; later mutations to the caller's original collection are not
    ///     reflected. A null list or a null entry is rejected with an
    ///     <see cref="ArgumentNullException"/>; empty-string entries are preserved
    ///     regardless of list length.
    /// </remarks>
    public IReadOnlyList<string> ArgumentList
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);

            foreach (string argument in value)
                ArgumentNullException.ThrowIfNull(argument, nameof(value));

            field = [.. value];
        }
    } = [];

    /// <summary>
    ///     Whether to enable window creation or not when the Command's Process is run.
    /// </summary>
    public bool WindowCreation { get; init; }

    /// <summary>
    ///     The environment variables to be set.
    /// </summary>
    /// <remarks>
    ///     Any supplied dictionary is captured as an immutable snapshot sorted by key using
    ///     ordinal comparison. This normalisation makes <see cref="Equals(ProcessConfiguration)"/>
    ///     and <see cref="GetHashCode"/> order-independent (two configurations carrying the same
    ///     variables in a different insertion order are considered equal) and avoids re-sorting
    ///     on every hash code computation. Because environment variable ordering is irrelevant
    ///     to the spawned process, this has no effect on process execution. The snapshot also
    ///     isolates the configuration from later mutations made to the caller's original
    ///     dictionary.
    ///     <para>
    ///         A null value for a variable removes that variable from the child process's
    ///         environment: the value inherited from the current process is not passed on. An
    ///         empty string instead sets an empty value and does not remove the variable. Null
    ///         values can be supplied through direct initialisation of this property and
    ///         through the <c>EnvironmentVariablesSpec</c> set methods, which record a null
    ///         value as the removal signal.
    ///     </para>
    /// </remarks>
    public IReadOnlyDictionary<string, string?> EnvironmentVariables
    {
        get;
        init => field = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, value);
    } = ImmutableSortedDictionary<string, string?>.Empty;

    /// <summary>
    ///     The credential to be used when executing the Command.
    /// </summary>
    public UserCredential Credential { get; init; } = UserCredential.Null;

    /// <summary>
    ///     Whether to use Shell Execution or not when executing the Command.
    /// </summary>
    /// <remarks>
    ///     Using Shell Execution whilst also Redirecting Standard Input will throw an Exception. This
    ///     is a known issue with the System Process class.
    /// </remarks>
    /// <seealso
    ///     href="https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandarderror" />
    public bool UseShellExecution
    {
        get;
        init
        {
            field = value;
#if NET11_0
            ValidateNullStandardHandles(this);
#endif
        }
    }

    /// <summary>
    ///     The Standard Input source to redirect Standard Input to if configured.
    /// </summary>
    /// <remarks>
    ///     Using Shell Execution whilst also Redirecting Standard Input will throw an Exception. This
    ///     is a known issue with the System Process class.
    ///     <para>
    ///         This member is obsolete and will be removed in CliInvoke 4.0, where standard input is
    ///         exposed exclusively as a <c>PipeSource</c> init property. Migrate with
    ///         <c>PipeSource.FromStream</c> (for example, <c>PipeSource.FromStream(streamWriter.BaseStream)</c>).
    ///         See <see href="https://github.com/alastairlundy/CliInvoke/blob/main/docs/adr/0004-standard-input-supersede.md">ADR 0004</see>.
    ///     </para>
    /// </remarks>
    /// <seealso
    ///     href="https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandarderror" />
    [Obsolete("StandardInput is superseded by the PipeSource stdin property and will be removed in CliInvoke 4.0. Migrate with PipeSource.FromStream, for example PipeSource.FromStream(streamWriter.BaseStream). See ADR 0004.", DiagnosticId = "CLIINV0001")]
    public StreamWriter? StandardInput
    {
        get;
        init
        {
            field = value;
#if NET11_0
            ValidateNullStandardHandles(this);
#endif
        }
    } = StreamWriter.Null;

    /// <summary>
    ///     Whether to redirect the Standard Input.
    /// </summary>
    public bool RedirectStandardInput
    {
        get;
        init
        {
            field = value;
#if NET11_0
            ValidateNullStandardHandles(this);
#endif
        }
    }

    /// <summary>
    /// Whether to redirect process Standard Output and Error.
    /// </summary>
    /// <remarks>
    ///     Defaults to <see langword="false" />. The constructors that take a
    ///     <see cref="TargetFilePath"/> set it to <see langword="true" /> unless their
    ///     <c>outputRedirection</c> argument says otherwise, so the default depends on which
    ///     constructor you call.
    /// </remarks>
    public bool OutputRedirection
    {
        get;
        init
        {
            field = value;
#if NET11_0
            ValidateNullStandardHandles(this);
#endif
        }
    }

#if NET11_0
    /// <summary>
    ///     Connects the process's standard input, standard output, and standard error to the
    ///     null device instead of inheriting the launcher's handles or opening pipes.
    /// </summary>
    /// <remarks>
    ///     Available on net11.0 only. The member does not exist on net10.0, so code that sets
    ///     it fails to compile there.
    ///     <para>
    ///         Standard input reads as empty input with an immediate end of file. Nothing
    ///         holds the launcher's standard output or standard error, because the child's
    ///         two output handles point at the null device.
    ///     </para>
    ///     <para>
    ///         Defaults to <see langword="false" />, which leaves handle wiring unchanged.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentException">
    ///     Thrown when set to <see langword="true" /> together with
    ///     <see cref="OutputRedirection"/>, <see cref="RedirectStandardInput"/>, a real
    ///     <see cref="StandardInput"/>, or <see cref="UseShellExecution"/>.
    /// </exception>
    public bool NullStandardHandles
    {
        get;
        init
        {
            field = value;
            ValidateNullStandardHandles(this);
        }
    }
#endif

    /// <summary>
    ///     The Process Resource Policy to be used for executing the Command.
    /// </summary>
    /// <remarks>
    ///     Process Resource Policy objects enable configuring Processor Affinity and other resource settings
    /// to be applied to the Command if supported by the currently running operating system.
    ///     <para>
    ///         Not all properties of a Process Resource Policy support all operating systems. Check
    ///         before configuring a property.
    ///     </para>
    /// </remarks>
    public ProcessResourcePolicy ResourcePolicy { get; init; } = ProcessResourcePolicy.Default;

    /// <summary>
    ///     The encoding to use for the Standard Input.
    /// </summary>
    /// <remarks>
    ///     Defaults to <see cref="Encoding.Default"/>, which is UTF-8 on .NET 10
    ///     and later. Callers can override this per-stream via the init property.
    ///     The control adapter applies this encoding only when standard input is
    ///     redirected (<see cref="RedirectStandardInput"/> is <c>true</c> and
    ///     <see cref="StandardInput"/> is not <c>null</c>).
    /// </remarks>
    public Encoding StandardInputEncoding { get; init; } = Encoding.Default;

    /// <summary>
    ///     The encoding to use for the Standard Output.
    /// </summary>
    /// <remarks>
    ///     Defaults to <see cref="Encoding.Default"/>, which is UTF-8 on .NET 10
    ///     and later. Callers can override this per-stream via the init property.
    ///     The control adapter applies this encoding only when standard output is
    ///     redirected (<see cref="OutputRedirection"/> is <c>true</c>).
    /// </remarks>
    public Encoding StandardOutputEncoding { get; init; } = Encoding.Default;

    /// <summary>
    ///     The encoding to use for the Standard Error.
    /// </summary>
    /// <remarks>
    ///     Defaults to <see cref="Encoding.Default"/>, which is UTF-8 on .NET 10
    ///     and later. Callers can override this per-stream via the init property.
    ///     The control adapter applies this encoding only when standard error is
    ///     redirected (<see cref="OutputRedirection"/> is <c>true</c>).
    /// </remarks>
    public Encoding StandardErrorEncoding { get; init; } = Encoding.Default;

#if NET11_0
    /// <summary>
    ///     Rejects standard-handle settings that contradict the null-device option.
    /// </summary>
    /// <exception cref="ArgumentException">
    ///     Thrown when <see cref="NullStandardHandles"/> is <see langword="true" /> and
    ///     another standard-handle setting contradicts it.
    /// </exception>
    private static void ValidateNullStandardHandles(ProcessConfiguration configuration)
    {
        if (!configuration.NullStandardHandles) return;

        if (configuration.OutputRedirection)
        {
            throw new ArgumentException(
                "NullStandardHandles cannot be combined with OutputRedirection.",
                nameof(configuration));
        }

        bool hasStandardInput = configuration.StandardInput is not null
                                && configuration.StandardInput != StreamWriter.Null;
        if (configuration.RedirectStandardInput || hasStandardInput)
        {
            throw new ArgumentException(
                "NullStandardHandles cannot be combined with redirected or supplied standard input.",
                nameof(configuration));
        }

        if (configuration.UseShellExecution)
        {
            throw new ArgumentException(
                "NullStandardHandles cannot be combined with UseShellExecution.",
                nameof(configuration));
        }
    }
#endif

    /// <summary>
    ///     Determines if a Process configuration is equal to another Process configuration.
    /// </summary>
    /// <param name="other">The other Process configuration to compare</param>
    /// <returns>True if both are equal to each other; false otherwise.</returns>
    public bool Equals(ProcessConfiguration? other)
    {
        if (other is null) return false;
        
        return PathsEqual(TargetFilePath, other.TargetFilePath)
               && EnvironmentVariablesEqual(EnvironmentVariables, other.EnvironmentVariables)
               && Arguments.Equals(other.Arguments, StringComparison.Ordinal)
               && ArgumentList.SequenceEqual(other.ArgumentList, StringComparer.Ordinal)
               && ResourcePolicy.Equals(other.ResourcePolicy)
               && PathsEqual(WorkingDirectoryPath, other.WorkingDirectoryPath)
               && UseShellExecution.Equals(other.UseShellExecution)
               && Credential.Equals(other.Credential)
               && RequiresAdministrator == other.RequiresAdministrator
               && WindowCreation == other.WindowCreation
               && ReferenceEquals(StandardInput?.BaseStream, other.StandardInput?.BaseStream)
               && RedirectStandardInput.Equals(other.RedirectStandardInput)
               && OutputRedirection == other.OutputRedirection
               && StandardInputEncoding.Equals(other.StandardInputEncoding)
               && StandardOutputEncoding.Equals(other.StandardOutputEncoding)
               && StandardErrorEncoding.Equals(other.StandardErrorEncoding);
    }

    /// <summary>
    ///     Compares two file paths using <see cref="StringComparison.OrdinalIgnoreCase"/> on
    ///     Windows (where file-system paths are case-insensitive) and
    ///     <see cref="StringComparison.Ordinal"/> elsewhere; see
    ///     <see cref="Internal.TargetFilePathNormalization.PathsEqual"/>.
    /// </summary>
    /// <param name="left">The first path to compare.</param>
    /// <param name="right">The second path to compare.</param>
    /// <returns><c>true</c> when both paths are equal under the platform comparison.</returns>
    private static bool PathsEqual(string left, string right)
        => Internal.TargetFilePathNormalization.PathsEqual(left, right);

    /// <summary>
    ///     Computes a hash code for a file path under the same platform-aware comparison as
    ///     <see cref="PathsEqual"/>, so that equal paths (per platform comparison) produce
    ///     equal hash codes; see <see cref="Internal.TargetFilePathNormalization.PathHashCode"/>.
    /// </summary>
    /// <param name="path">The file path to hash.</param>
    /// <returns>A hash code consistent with <see cref="PathsEqual"/>.</returns>
    private static int PathHashCode(string path)
        => Internal.TargetFilePathNormalization.PathHashCode(path);

    /// <summary>
    ///     Compares two environment-variable dictionaries using ordinal string comparison for
    ///     both keys and values.
    /// </summary>
    /// <remarks>
    ///     Compares the strings directly rather than the <c>KeyValuePair</c> elements: pairs do
    ///     not override <c>Equals</c>/<c>GetHashCode</c>, so default struct equality would box
    ///     every pair and fall back to reflection. A matching count plus a successful lookup for
    ///     every key proves set equality, so enumeration order is irrelevant even though both
    ///     operands are snapshots normalised by <see cref="EnvironmentVariables"/>.
    /// </remarks>
    /// <param name="left">The environment variables of the configuration being compared.</param>
    /// <param name="right">The environment variables of the other configuration.</param>
    /// <returns>
    ///     <c>true</c> when both dictionaries hold identical keys and values under ordinal
    ///     comparison; otherwise, <c>false</c>.
    /// </returns>
    private static bool EnvironmentVariablesEqual(
        IReadOnlyDictionary<string, string?> left,
        IReadOnlyDictionary<string, string?> right)
    {
        if (left.Count != right.Count)
            return false;

        foreach (KeyValuePair<string, string?> pair in left)
        {
            if (!right.TryGetValue(pair.Key, out string? value)
                || !string.Equals(pair.Value, value, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Determines if a Process configuration is equal to another object.
    /// </summary>
    /// <param name="obj">The object to compare against.</param>
    /// <returns>True if both are equal to each other; false otherwise.</returns>
    public override bool Equals(object? obj)
    {
        if (obj is null) return false;

        if (obj is ProcessConfiguration other) return Equals(other);

        return false;
    }

    /// <summary>
    ///     Returns the hash code for the current ProcessConfiguration.
    /// </summary>
    /// <returns>The hash code for the current ProcessConfiguration.</returns>
    public override int GetHashCode()
    {
        HashCode hashCode = new();

        hashCode.Add(PathHashCode(TargetFilePath));
        hashCode.Add(Arguments, StringComparer.Ordinal);
        foreach (string arg in ArgumentList)
            hashCode.Add(arg, StringComparer.Ordinal);
        hashCode.Add(PathHashCode(WorkingDirectoryPath));
        foreach (KeyValuePair<string, string?> kvp in EnvironmentVariables)
        {
            hashCode.Add(kvp.Key, StringComparer.Ordinal);
            hashCode.Add(kvp.Value, StringComparer.Ordinal);
        }

        hashCode.Add(Credential);
        hashCode.Add(RequiresAdministrator);
        hashCode.Add(WindowCreation);
        hashCode.Add(UseShellExecution);
        hashCode.Add(RedirectStandardInput);
        hashCode.Add(OutputRedirection);

        hashCode.Add(StandardInput?.BaseStream);
        hashCode.Add(ResourcePolicy);
        hashCode.Add(StandardInputEncoding);
        hashCode.Add(StandardOutputEncoding);
        hashCode.Add(StandardErrorEncoding);

        return hashCode.ToHashCode();
    }

    /// <summary>
    ///     Determines if a Process configuration is equal to another Process configuration.
    /// </summary>
    /// <param name="left">A Process configuration to be compared.</param>
    /// <param name="right">The other Process configuration to be compared.</param>
    /// <returns>True if both Process configurations are equal to each other; false otherwise.</returns>
    /// <remarks>
    ///     Returns <see langword="false" /> when either operand is <see langword="null" />,
    ///     including when both operands are <see langword="null" />; unlike the
    ///     <c>==</c> operator, which treats two null references as equal.
    /// </remarks>
    public static bool Equals(ProcessConfiguration? left, ProcessConfiguration? right)
    {
        if (left is null || right is null) return false;

        return left.Equals(right);
    }

    /// <summary>
    ///     Determines if a Process configuration is equal to another Process configuration.
    /// </summary>
    /// <param name="left">A Process configuration to be compared.</param>
    /// <param name="right">The other Process configuration to be compared.</param>
    /// <returns>True if both Process configurations are equal to each other; false otherwise.</returns>
    public static bool operator ==(ProcessConfiguration? left, ProcessConfiguration? right)
    {
        if (left is null)
            return right is null;

        return left.Equals(right);
    }

    /// <summary>
    ///     Determines if a Process Configuration is not equal to another Process configuration.
    /// </summary>
    /// <param name="left">A Process configuration to be compared.</param>
    /// <param name="right">The other Process configuration to be compared.</param>
    /// <returns>True if both Process configurations are not equal to each other; false otherwise.</returns>
    public static bool operator !=(ProcessConfiguration? left, ProcessConfiguration? right)
    {
        if (left is null)
            return right is not null;

        return !left.Equals(right);
    }

    /// <summary>
    ///     Returns a string representation of the Command configuration.
    /// </summary>
    /// <returns>A string representation of the Command configuration.</returns>
    public override string ToString()
    {
        StringBuilder stringBuilder = new();

        stringBuilder.Append($"{TargetFilePath} {Arguments}");
        
        if (!string.IsNullOrEmpty(WorkingDirectoryPath))
        {
            stringBuilder.Append($" ({Resources
                .Labels_ProcessConfiguration_ToString_WorkingDirectory}: {WorkingDirectoryPath})");
        }
        
        if (RequiresAdministrator)
        {
            stringBuilder.Append($"{Environment.NewLine} {Resources
                .Labels_ProcessConfiguration_ToString_RequiresAdmin}");
        }

        if (UseShellExecution)
        {
            stringBuilder.Append($"{Environment.NewLine} {Resources
                .Labels_ProcessConfiguration_ToString_ShellExecution}");
        }
        
        return stringBuilder.ToString();
    }
}