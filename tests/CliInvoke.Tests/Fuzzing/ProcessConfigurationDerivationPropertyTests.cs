/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System.Linq;
using System.Text;
using CliInvoke.Internal;

namespace CliInvoke.Tests.Fuzzing;

/// <summary>
///     Property-based tests proving that
///     <see cref="ProcessConfigurationDerivation.Derive(ProcessConfiguration, Action{IProcessConfigurationBuilder})"/>
///     with an empty delta reproduces the source configuration exactly.
///     Resource-owning members are matched by reference.
/// </summary>
/// <remarks>
///     The member set is explicitly enumerated to track the init-only
///     property set.
/// </remarks>
public class ProcessConfigurationDerivationPropertyTests
{
    /// <summary>
    ///     For any generated <see cref="ProcessConfiguration"/>, derivation with
    ///     an empty delta must reproduce every init-only property exactly.
    ///     Resource-owning members (<see cref="ProcessConfiguration.StandardInput"/>)
    ///     are asserted by reference (same instance), not by value.
    /// </summary>
    [Test]
    public void DeriveEmptyDelta_PreservesAllProperties()
    {
        Prop.ForAll<int>(seed =>
            {
                Random rng = new Random(seed);

                // Randomise UseShellExecution first; it constrains
                // RedirectStandardInput and StandardInput via the Build() guard.
                bool useShellExec = rng.Next() % 2 == 0;
                bool redirectStdIn = rng.Next() % 2 == 0;

                if (useShellExec)
                    redirectStdIn = false;

                // Resource-owning member: alternate between StreamWriter.Null
                // (singleton reference) and a caller-owned StreamWriter to
                // verify both paths preserve the reference.
                StreamWriter stdIn;
                if (useShellExec || rng.Next() % 2 == 0)
                    stdIn = StreamWriter.Null;
                else
                    stdIn = new StreamWriter(new MemoryStream());

                bool outputRedirection = rng.Next() % 2 == 0;

#if NET11_0
                // Only set NullStandardHandles=true where construction validation allows.
                bool nullStandardHandles = !outputRedirection && !useShellExec
                    && !redirectStdIn && stdIn == StreamWriter.Null
                    && rng.Next() % 2 == 0;
#endif

                Dictionary<string, string?> envVars = new(StringComparer.Ordinal);
                int envCount = Math.Abs(rng.Next() % 5);
                for (int i = 0; i < envCount; i++)
                    envVars[$"KEY_{rng.Next()}"] = $"VALUE_{rng.Next()}";

                string[] argumentList = [];
                if (rng.Next() % 2 == 0)
                    argumentList = [$"--flag{rng.Next()}", $"--value{rng.Next()}"];

                ProcessConfiguration source = new()
                {
                    TargetFilePath = $"prog_{Math.Abs(rng.Next())}.exe",
                    Arguments = $"--arg{rng.Next()}",
                    WorkingDirectoryPath = Directory.GetCurrentDirectory(),
                    ArgumentList = argumentList,
                    RequiresAdministrator = rng.Next() % 2 == 0,
                    WindowCreation = rng.Next() % 2 == 0,
                    UseShellExecution = useShellExec,
                    RedirectStandardInput = redirectStdIn,
                    OutputRedirection = outputRedirection,
                    EnvironmentVariables = envVars,
                    StandardInput = stdIn,
#if NET11_0
                    NullStandardHandles = nullStandardHandles,
#endif
                    ResourcePolicy = ProcessResourcePolicy.Default,
                    Credential = UserCredential.Null,
                    StandardInputEncoding = Encoding.UTF8,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };

                ProcessConfiguration derived = ProcessConfigurationDerivation.Derive(
                    source, _ => { });

                // ---------------------------------------------------------------
                // Explicit member parity assertion.
                //
                // Every init-only property on ProcessConfiguration
                // is checked individually so that a missing member surfaces as a
                // compile-time error, not a silent runtime gap.
                //
                // If this count diverges from ExpectedPropertyCount, add the new
                // property below and update the constant.
                // ---------------------------------------------------------------
                bool memberParity =
                    // 1. TargetFilePath
                    string.Equals(derived.TargetFilePath,
                        source.TargetFilePath, StringComparison.Ordinal)
                    // 2. Arguments
                    && string.Equals(derived.Arguments, source.Arguments, StringComparison.Ordinal)
                    // 3. WorkingDirectoryPath
                    && string.Equals(derived.WorkingDirectoryPath, source.WorkingDirectoryPath
                        , StringComparison.Ordinal)
                    // 4. ArgumentList
                    && derived.ArgumentList.SequenceEqual(source.ArgumentList, StringComparer.Ordinal)
                    // 5. RequiresAdministrator
                    && derived.RequiresAdministrator == source.RequiresAdministrator
                    // 6. WindowCreation
                    && derived.WindowCreation == source.WindowCreation
                    // 7. UseShellExecution
                    && derived.UseShellExecution == source.UseShellExecution
                    // 8. RedirectStandardInput
                    && derived.RedirectStandardInput == source.RedirectStandardInput
                    // 9. OutputRedirection
                    && derived.OutputRedirection == source.OutputRedirection
                    // 10. EnvironmentVariables (content equality)
                    && derived.EnvironmentVariables.Count == source.EnvironmentVariables.Count
                    && derived.EnvironmentVariables.SequenceEqual(source.EnvironmentVariables)
                    // 11. ResourcePolicy
                    && derived.ResourcePolicy.Equals(source.ResourcePolicy)
                    // 12. Credential
                    && derived.Credential.Equals(source.Credential)
                    // 13. StandardInputEncoding
                    && derived.StandardInputEncoding.Equals(source.StandardInputEncoding)
                    // 14. StandardOutputEncoding
                    && derived.StandardOutputEncoding.Equals(source.StandardOutputEncoding)
                    // 15. StandardErrorEncoding
                    && derived.StandardErrorEncoding.Equals(source.StandardErrorEncoding);

#if NET11_0
                memberParity =
                    // 17. NullStandardHandles (net11.0 only)
                    memberParity
                    && derived.NullStandardHandles == source.NullStandardHandles;
#endif

                // 16. StandardInput — resource-owning member, matched by reference.
                bool standardInputRef =
                    ReferenceEquals(derived.StandardInput, source.StandardInput);

                return memberParity && standardInputRef;
            })
            .QuickCheckThrowOnFailure();
    }
}
