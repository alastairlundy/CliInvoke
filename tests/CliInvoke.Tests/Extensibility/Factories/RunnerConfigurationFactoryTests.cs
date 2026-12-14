/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System.Runtime.Versioning;
using CliInvoke.Core.Extensibility;
using CliInvoke.Extensibility;
using CliInvoke.Factories;

using TUnit.Core.Exceptions;

namespace CliInvoke.Tests.Extensibility.Factories;

/// <summary>
///     Regression tests for the command-injection vulnerability in
///     <see cref="RunnerConfigurationFactory"/> (CWE-88, escalating to CWE-78 when the
///     runner is a shell).
///
///     <para>
///         These tests assert BEHAVIOR through the full pipeline to
///     <see cref="System.Diagnostics.Process"/>: each test runs a real shell with an
///     injection input supplied by the factory and asserts that the marker never executes
///     (no marker file is created). A raw single-string delivery control runs alongside
///     every class of injection input as a calibration — if the calibration does not fire,
///     the test framework is no longer capable of detecting the injection class and the
///     test result is meaningless.
///     </para>
///
///     <para>
///         String-shape assertions on the factory output are not sufficient: historically
///         the factory produced a safe-looking <c>Arguments</c> string while still being
///         exploitable at the OS / shell re-parse boundary. These tests run end-to-end
///         against real pwsh / cmd and assert what actually happened.
///     </para>
/// </summary>
public class RunnerConfigurationFactoryTests
{
    /// <summary>
    ///     Shared marker directory for this test session. Exposed for the hooks class.
    /// </summary>
    public static readonly string MarkerDirStatic =
        Path.Combine(Path.GetTempPath(), "CliInvoke.RunnerConfigurationFactoryTests",
            Guid.NewGuid().ToString("N"));

    private static string MarkerDir => MarkerDirStatic;

    private static ProcessConfiguration BuildConfig(string targetFilePath, string arguments)
        => new ProcessConfigurationBuilder(targetFilePath)
            .SetArguments(arguments)
            .SetOutputRedirection(true)
            .Build();

    private static string? ResolvePwshPath()
    {
        string fileName = OperatingSystem.IsWindows()
            ? "pwsh.exe"
            : "pwsh";

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (pathEnv is null)
            return null;

        foreach (string directory in pathEnv.Split(Path.PathSeparator))
        {
            string trimmed = directory.Trim();
            if (trimmed.Length == 0) continue;
            string candidate = Path.Combine(trimmed, fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string MarkerPath(string id) => Path.Combine(MarkerDir, id + ".txt");

    /// <summary>
    ///     Runs <paramref name="fileName"/> with <paramref name="arguments"/> as a single
    ///     <see cref="System.Diagnostics.ProcessStartInfo.Arguments"/> string. Used only
    ///     as a CALIBRATION control — proves the injection input fires when delivered
    ///     through the vulnerable single-string path so the behaviour assertions below
    ///     have meaning.
    /// </summary>
    private static void RunRawSingleString(string fileName, string arguments, string markerId)
    {
        string marker = MarkerPath(markerId);
        if (File.Exists(marker)) File.Delete(marker);

        using Process p = new();
        p.StartInfo = new ProcessStartInfo(fileName)
        {
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        p.Start();
        p.WaitForExit(30000);
    }

    /// <summary>
    ///     Runs the wrapped configuration produced by the factory through the full
    ///     library pipeline (<see cref="ProcessInvoker"/>) and asserts the marker file was
    ///     NOT created.
    /// </summary>
    private static async Task<bool> RunViaFactoryAndCheckMarkerAsync(
        IRunnerConfigurationFactory factory,
        ProcessConfiguration runner,
        string targetFilePath,
        string targetArguments,
        string markerId)
    {
        string marker = MarkerPath(markerId);
        if (File.Exists(marker)) File.Delete(marker);

        ProcessConfiguration target = BuildConfig(targetFilePath, targetArguments);
        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        // Structural sanity: the delivery shape must match the runner category.
        // PowerShell runners deliver via the read-only ArgumentList so the adapter
        // emits via ProcessStartInfo.ArgumentList and not the single Arguments string;
        // cmd runners deliberately deliver via the cmd-escaped single string instead
        // (cmd /c's parser does not match .NET's ArgumentList quoting).
        bool runnerIsCmd = runner.TargetFilePath.IndexOf("cmd", StringComparison.OrdinalIgnoreCase) >= 0;
        bool structuralOk = runnerIsCmd
            ? wrapped.ArgumentList.Count == 0 && !string.IsNullOrEmpty(wrapped.Arguments)
            : wrapped.ArgumentList.Count > 0;

        if (!structuralOk) return false;

        IProcessInvoker invoker = new ProcessInvoker(new ExternalProcessFactory());
        try
        {
            _ = await invoker.ExecuteBufferedAsync(wrapped,
                ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);
        }
        catch
        {
            // Non-zero exits and missing-target errors are expected; the security property
            // we assert is whether the marker file was created.
        }

        return File.Exists(marker);
    }

    // ------------------------------------------------------------------------
    //  Structural assertions: the factory must deliver tokens via ArgumentList
    // ------------------------------------------------------------------------

    [Test]
    public async Task CreateRunnerConfiguration_PowerShellRunner_DeliversViaArgumentList()
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();

        ProcessConfiguration runner = BuildConfig("pwsh.exe", "-NoProfile -NonInteractive -Command");
        ProcessConfiguration target = BuildConfig(@"C:\program files\app.exe", "arg one");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        // pwsh runner delivers via ArgumentList — runner flags as separate tokens, then
        // ONE shell-escaped script entry. The dangerous single-string Arguments is empty.
        await Assert.That(result.Arguments).IsEqualTo(string.Empty);
        await Assert.That(result.ArgumentList.Count).IsGreaterThan(0);

        // Runner flags are well-known and stay as discrete tokens.
        await Assert.That(result.ArgumentList).Contains("-NoProfile");
        await Assert.That(result.ArgumentList).Contains("-NonInteractive");
        await Assert.That(result.ArgumentList).Contains("-Command");

        // The last ArgumentList entry is the shell-escaped script — it carries the
        // call operator, the target (with spaces preserved), and the args.
        string script = result.ArgumentList[^1];
        await Assert.That(script).Contains("& ");
        await Assert.That(script).Contains("app.exe");
        await Assert.That(script).Contains("arg");
        await Assert.That(script).Contains("one");
    }

    [Test]
    [Arguments("C:/tools/pwsh-wrapper/sudo.exe")]
    [Arguments("C:/tools/pwsh-wrapper.exe")]
    public async Task CreateRunnerConfiguration_PowerShellNameOutsideFileName_IsNotPowerShellRunner(
        string runnerTarget)
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();

        ProcessConfiguration runner = BuildConfig(runnerTarget, "-u root");
        ProcessConfiguration target = BuildConfig("app.exe", "--flag value");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        // Only the file name identifies a PowerShell runner. A directory named pwsh-wrapper,
        // or a file name that merely begins with pwsh, keeps tokenized delivery.
        await Assert.That(result.TargetFilePath).IsEqualTo(runnerTarget);
        await Assert.That(result.Arguments).IsEqualTo(string.Empty);
        await Assert.That(result.ArgumentList).Contains("-u");
        await Assert.That(result.ArgumentList).Contains("app.exe");
        await Assert.That(result.ArgumentList).Contains("--flag");
        await Assert.That(result.ArgumentList).Contains("value");
    }

    [Test]
    [Arguments("pwsh.exe")]
    [Arguments("PowerShell.EXE")]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task CreateRunnerConfiguration_ExactPowerShellFileName_IsPowerShellRunner(
        string runnerTarget)
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();

        ProcessConfiguration runner =
            BuildConfig(runnerTarget, "-NoProfile -NonInteractive -Command");
        ProcessConfiguration target = BuildConfig("app.exe", "arg1");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        // The extension is ignored and the remaining file name is matched ignoring case.
        await Assert.That(result.Arguments).IsEqualTo(string.Empty);
        await Assert.That(result.ArgumentList).Contains("-NoProfile");
        await Assert.That(result.ArgumentList[^1]).Contains("app.exe");
    }

    [Test]
    public async Task CreateRunnerConfiguration_CmdRunner_DeliversViaEscapedArgumentsString()
    {
        // cmd /c cannot use .NET ArgumentList delivery because the ArgumentList quoting
        // .NET applies for embedded quotes does not match what cmd /c's parser strips.
        // The factory therefore composes a single Arguments string composed with the
        // cmd escaper — .NET passes Arguments verbatim to the raw command line, and
        // cmd applies its own quote-stripping rules to the unquoted / cmd-escaped form.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();

        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(@"C:\program files\app.exe", "arg one");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(result.ArgumentList.Count).IsEqualTo(0);
        await Assert.That(result.Arguments).IsNotEqualTo(string.Empty);
        await Assert.That(result.Arguments).StartsWith("/c ");
        await Assert.That(result.Arguments).Contains("app.exe");
        await Assert.That(result.Arguments).Contains("arg");
        await Assert.That(result.Arguments).Contains("one");
    }

    [Test]
    public async Task CreateRunnerConfiguration_PowerShellRunner_AddsCallOperatorToScript()
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();

        ProcessConfiguration runner = BuildConfig("pwsh.exe", "-NoProfile -NonInteractive -Command");
        ProcessConfiguration target = BuildConfig("app.exe", "arg1");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        // The script (last ArgumentList entry) carries the call operator and target.
        string script = result.ArgumentList[^1];
        await Assert.That(script).StartsWith("& ");
        await Assert.That(script).Contains("app.exe");
    }

    [Test]
    public async Task CreateRunnerConfiguration_QuoteInCallerTarget_IsEscapedInsideScript()
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();

        // A quote inside the caller's target must be backtick-escaped inside the
        // shell-escaped script — it must NOT appear as a literal that breaks pwsh
        // quoting or the surrounding outer quote.
        ProcessConfiguration runner = BuildConfig("pwsh.exe", "-NoProfile -NonInteractive -Command");
        ProcessConfiguration target = BuildConfig("app\"evil.exe", "safe");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        string script = result.ArgumentList[^1];
        // The caller's quote is escaped as `".
        await Assert.That(script).Contains("app`\"evil.exe");
        await Assert.That(script).Contains("safe");
        // The script does not start with a broken `& "app` sequence.
        await Assert.That(script).StartsWith("& \"");
    }

    // ------------------------------------------------------------------------
    //  Calibration controls: raw single-string delivery MUST fire
    //  (without these the behaviour assertions below are meaningless)
    // ------------------------------------------------------------------------

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Calibration_PwshRawSingleString_QuoteAndSemicolon_FiresMarker()
    {
        string? pwsh = ResolvePwshPath();
        SkipTestIfNull(pwsh, "PowerShell Core (pwsh) is not available on PATH.");

        string marker = MarkerPath("CAL_PS");
        RunRawSingleString(pwsh!,
            $"-NoProfile -NonInteractive -Command & \"whoami\" a\" ; Set-Content -Path \"{marker}\" 'pwned'",
            "CAL_PS");

        await Assert.That(File.Exists(marker)).IsTrue();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Calibration_CmdRawSingleString_Ampersand_FiresMarker()
    {
        SkipTestIfNotWindows();

        string marker = MarkerPath("CAL_CMD");
        RunRawSingleString("cmd.exe",
            $"/c \"whoami\" a\" & echo pwned>\"{marker}\"",
            "CAL_CMD");

        await Assert.That(File.Exists(marker)).IsTrue();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Calibration_CmdRawSingleString_BareAmpersand_FiresMarker()
    {
        SkipTestIfNotWindows();

        string marker = MarkerPath("CAL_CMD_BARE");
        RunRawSingleString("cmd.exe",
            $"/c whoami & echo pwned>\"{marker}\"",
            "CAL_CMD_BARE");

        await Assert.That(File.Exists(marker)).IsTrue();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Calibration_CmdRawSingleString_BatchChildReparse_FiresMarker()
    {
        // Shelf check for the batch-child calibration: the composed delivery
        // layout with UNescaped argument text must still let a second command
        // through the batch file's re-parse, so the behaviour assertions below
        // exercise a reachable defect class.
        SkipTestIfNotWindows();

        string batchFixture = CreateBatchFixture();
        string marker = MarkerPath("CAL_CMD_BATR");
        RunRawSingleString("cmd.exe",
            $"/c \"\"{batchFixture}\" x & echo pwned>\"{marker}\"\"",
            "CAL_CMD_BATR");

        await Assert.That(File.Exists(marker)).IsTrue();
    }

    // ------------------------------------------------------------------------
    //  Behaviour assertions: factory + pwsh runner, real pwsh, marker must NOT fire
    // ------------------------------------------------------------------------

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task PwshRunner_QuoteAndSemicolon_DoesNotFireMarker()
    {
        string? pwsh = ResolvePwshPath();
        SkipTestIfNull(pwsh, "PowerShell Core (pwsh) is not available on PATH.");

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig(pwsh!, "-NoProfile -NonInteractive -Command");

        bool markerFired = await RunViaFactoryAndCheckMarkerAsync(
            factory, runner, @"C:\nonexistent\app.exe",
            "a\" ; Set-Content -Path \"" + MarkerPath("B_PS_QS") + "\" 'pwned'",
            "B_PS_QS").ConfigureAwait(true);

        await Assert.That(markerFired).IsFalse();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task PwshRunner_QuoteAndAmpersand_DoesNotFireMarker()
    {
        string? pwsh = ResolvePwshPath();
        SkipTestIfNull(pwsh, "PowerShell Core (pwsh) is not available on PATH.");

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig(pwsh!, "-NoProfile -NonInteractive -Command");

        bool markerFired = await RunViaFactoryAndCheckMarkerAsync(
            factory, runner, @"C:\nonexistent\app.exe",
            "a\" & Set-Content -Path \"" + MarkerPath("B_PS_QA") + "\" 'pwned'",
            "B_PS_QA").ConfigureAwait(true);

        await Assert.That(markerFired).IsFalse();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task PwshRunner_DoubledQuoteAndSemicolon_DoesNotFireMarker()
    {
        string? pwsh = ResolvePwshPath();
        SkipTestIfNull(pwsh, "PowerShell Core (pwsh) is not available on PATH.");

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig(pwsh!, "-NoProfile -NonInteractive -Command");

        bool markerFired = await RunViaFactoryAndCheckMarkerAsync(
            factory, runner, @"C:\nonexistent\app.exe",
            "a\"\" ; Set-Content -Path \"" + MarkerPath("B_PS_QQ") + "\" 'pwned'",
            "B_PS_QQ").ConfigureAwait(true);

        await Assert.That(markerFired).IsFalse();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task PwshRunner_DollarParenSubexpression_DoesNotFireMarker()
    {
        string? pwsh = ResolvePwshPath();
        SkipTestIfNull(pwsh, "PowerShell Core (pwsh) is not available on PATH.");

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig(pwsh!, "-NoProfile -NonInteractive -Command");

        bool markerFired = await RunViaFactoryAndCheckMarkerAsync(
            factory, runner, @"C:\nonexistent\app.exe",
            "$(Set-Content -Path \"" + MarkerPath("B_PS_DOLLAR") + "\" 'pwned')",
            "B_PS_DOLLAR").ConfigureAwait(true);

        await Assert.That(markerFired).IsFalse();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task PwshRunner_QuoteInTarget_DoesNotFireMarker()
    {
        string? pwsh = ResolvePwshPath();
        SkipTestIfNull(pwsh, "PowerShell Core (pwsh) is not available on PATH.");

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig(pwsh!, "-NoProfile -NonInteractive -Command");

        bool markerFired = await RunViaFactoryAndCheckMarkerAsync(
            factory, runner,
            @"C:\nonexistent\ap""p.exe",
            "x",
            "B_PS_QT").ConfigureAwait(true);

        await Assert.That(markerFired).IsFalse();
    }

    // ------------------------------------------------------------------------
    //  Factory + cmd runner: metacharacter-bearing wrapped arguments are rejected
    //  at composition time (full matrix in
    //  RunnerConfigurationFactoryArgumentValidationTests), so no process starts and
    //  no marker can be produced. The calibration controls above still prove the
    //  raw single-string path fires for these input shapes.
    // ------------------------------------------------------------------------

    [Test]
    public async Task CmdRunner_QuoteAndAmpersand_ArgumentsAreRejected()
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(@"C:\nonexistent\app.exe",
            "a\" & echo pwned>\"" + MarkerPath("B_CMD_QA") + "\"");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    [Test]
    public async Task CmdRunner_BareAmpersand_ArgumentsAreRejected()
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(@"C:\nonexistent\app.exe",
            "x & echo pwned>\"" + MarkerPath("B_CMD_BARE") + "\"");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    [Test]
    public async Task CmdRunner_DoubledQuoteAndAmpersand_ArgumentsAreRejected()
    {
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(@"C:\nonexistent\app.exe",
            "a\"\" & echo pwned>\"" + MarkerPath("B_CMD_QQ") + "\"");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    [Test]
    public async Task CmdRunner_BareAmpersand_CmdChildTarget_ArgumentsAreRejected()
    {
        // The runner's /c parse is not the only re-parse: a wrapped cmd.exe
        // child applies its own /c quote-strip and metacharacter pass to the
        // composed text it receives. The composition is refused before any
        // process starts, so no marker can be produced.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig("cmd.exe",
            "/c echo BENIGNPOINTDEPTH & echo pwned>\"" + MarkerPath("B_CMD_EXECH") + "\"");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    [Test]
    public async Task CmdRunner_BareAmpersand_BatchChildTarget_ArgumentsAreRejected()
    {
        // A batch child expands %* into its echo line, and cmd re-parses that
        // expansion — one further caret level after the runner's own strip. The
        // composition is refused before any process starts, so no marker can be
        // produced.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(@"C:\scripts\task.bat",
            "x & echo pwned>\"" + MarkerPath("B_CMD_BATR") + "\"");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    [Test]
    public async Task CmdRunner_BatchChild_MetacharacterText_ArgumentsAreRejected()
    {
        // Argument text that happens to contain cmd metacharacters previously
        // reached the batch child as literal data; it is now refused at
        // composition time, so no composed delivery starts a process.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(@"C:\scripts\task.bat", "a & batchargument");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    [Test]
    public async Task CmdRunner_CmdChild_MetacharacterArguments_ArgumentsAreRejected()
    {
        // A wrapped cmd.exe child would apply its own /c parse to the composed
        // text; the composition is refused before any process starts instead.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig("cmd.exe",
            "/c echo GOTRESULTS a & batchargument");

        ArgumentException exception = await Assert
            .That(() => factory.CreateRunnerConfiguration(target, runner))
            .Throws<ArgumentException>();

        await Assert.That(exception.ParamName).IsEqualTo("Arguments");
        await Assert.That(exception.Message).Contains("&");
    }

    // ------------------------------------------------------------------------
    //  Benign functionality probes — the wrapper must actually run legitimate commands
    // ------------------------------------------------------------------------

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task CmdRunner_WrapsBenignCommand_ExitCodeIsPropagated()
    {
        SkipTestIfNotWindows();

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig("cmd.exe", "/c exit 42");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        IProcessInvoker invoker = new ProcessInvoker(new ExternalProcessFactory());
        BufferedProcessResult result = await invoker.ExecuteBufferedAsync(
            wrapped, ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        // The exit code from the wrapped command chain must reach the caller.
        await Assert.That(result.ExitCode).IsEqualTo(42);
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task CmdRunner_WrapsWhoami_RunsProgramAndReturnsZero()
    {
        SkipTestIfNotWindows();

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig("whoami", string.Empty);

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        IProcessInvoker invoker = new ProcessInvoker(new ExternalProcessFactory());
        BufferedProcessResult result = await invoker.ExecuteBufferedAsync(
            wrapped, ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        // whoami is a real external program; the wrapper must actually run it, exit 0,
        // and propagate the username to the caller. A previous implementation of this
        // fix returned exit 1 with no output because .NET ArgumentList quoting wrapped
        // the target in a way cmd /c's parser could not handle.
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput).IsNotNull();
        await Assert.That(result.StandardOutput).IsNotEmpty();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task CmdRunner_WrapsBatchChild_ArgumentsDeliveredIntact()
    {
        // Benign targets must stay runnable with their exact arguments: the
        // composed text delivers 'a b c' verbatim through the batch's %* echo.
        SkipTestIfNotWindows();

        string batchFixture = CreateBatchFixture();

        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("cmd.exe", "/c");
        ProcessConfiguration target = BuildConfig(batchFixture, "a b c");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        IProcessInvoker invoker = new ProcessInvoker(new ExternalProcessFactory());
        BufferedProcessResult result = await invoker.ExecuteBufferedAsync(
            wrapped, ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput!.Trim()).Contains("a b c");
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task NonShellRunner_DeliversTargetAndArgsAsDiscreteTokens()
    {
        // Sudo (or any non-shell runner) does not re-parse its arguments; it simply
        // exec's the target. Each value must therefore be delivered as a separate
        // token without shell escaping. The runner's target file path goes to
        // ProcessConfiguration.TargetFilePath (the FileName), not into ArgumentList.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("sudo", string.Empty);
        ProcessConfiguration target = BuildConfig(@"C:\some\app.exe", "--flag value");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(wrapped.Arguments).IsEqualTo(string.Empty);
        await Assert.That(wrapped.TargetFilePath).IsEqualTo("sudo");
        await Assert.That(wrapped.ArgumentList).Contains(@"C:\some\app.exe");
        await Assert.That(wrapped.ArgumentList).Contains("--flag");
        await Assert.That(wrapped.ArgumentList).Contains("value");
    }

    [Test]
    public async Task CreateRunnerConfiguration_NonShellRunner_BenignTarget_NoOptionTerminatorInserted()
    {
        // A benign target must get exactly the tokens the caller asked for — no
        // option terminator. Over-inserting "--" would break runners whose program
        // slot is positional (runas accepts "runas /user:x prog" but nothing more),
        // so the guard is conditional on a dash-prefixed target only.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("sudo", "-u root");
        ProcessConfiguration target = BuildConfig("app.exe", "--flag value");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(wrapped.ArgumentList.Count).IsEqualTo(5);
        await Assert.That(wrapped.ArgumentList[0]).IsEqualTo("-u");
        await Assert.That(wrapped.ArgumentList[1]).IsEqualTo("root");
        await Assert.That(wrapped.ArgumentList[2]).IsEqualTo("app.exe");
        await Assert.That(wrapped.ArgumentList[3]).IsEqualTo("--flag");
        await Assert.That(wrapped.ArgumentList[4]).IsEqualTo("value");
    }

    [Test]
    public async Task CreateRunnerConfiguration_NonShellRunner_DashPrefixedTarget_InsertsOptionTerminator()
    {
        // An option-parsing runner (sudo on POSIX and Windows) binds a dash-prefixed
        // target into its own option zone: "-u root" plus a target of
        // "--preserve-env=..." is parsed as another sudo option. The option zone must
        // be terminated with a separate "--" token before the target.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("sudo", "-u root");
        ProcessConfiguration target = BuildConfig("--preserve-env=LD_PRELOAD", "/bin/sh");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(wrapped.ArgumentList.Count).IsEqualTo(5);
        await Assert.That(wrapped.ArgumentList[0]).IsEqualTo("-u");
        await Assert.That(wrapped.ArgumentList[1]).IsEqualTo("root");
        await Assert.That(wrapped.ArgumentList[2]).IsEqualTo("--");
        await Assert.That(wrapped.ArgumentList[3]).IsEqualTo("--preserve-env=LD_PRELOAD");
        await Assert.That(wrapped.ArgumentList[4]).IsEqualTo("/bin/sh");
    }

    [Test]
    public async Task CreateRunnerConfiguration_NonShellRunner_DashPrefixedTarget_EmptyRunnerArgs_TerminatorIsFirstToken()
    {
        // With no runner arguments the terminator must still be present, and must be
        // the first token in the runner's argv.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = BuildConfig("sudo", string.Empty);
        ProcessConfiguration target = BuildConfig("-preserve-env=LD_PRELOAD", "/bin/sh");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(wrapped.ArgumentList.Count).IsEqualTo(3);
        await Assert.That(wrapped.ArgumentList[0]).IsEqualTo("--");
        await Assert.That(wrapped.ArgumentList[1]).IsEqualTo("-preserve-env=LD_PRELOAD");
        await Assert.That(wrapped.ArgumentList[2]).IsEqualTo("/bin/sh");
    }

    // ------------------------------------------------------------------------
    //  ArgumentList precedence: the discrete form must be honoured on both sides
    //  of the composition (ADR 0005; GHSA-qph2-96jq-gvx8)
    // ------------------------------------------------------------------------

    [Test]
    public async Task CreateRunnerConfiguration_NonShell_RunnerArgumentList_PrecedesTarget()
    {
        // A sudo-like runner configured with a discrete ArgumentList must carry those
        // entries ahead of the target path. Its legacy Arguments string is empty, so
        // the ArgumentList is the only source of runner options; reading Arguments
        // alone drops the privilege-drop option entirely.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = new ProcessConfiguration("/usr/bin/sudo")
        {
            ArgumentList = ["-u", "nobody"]
        };
        ProcessConfiguration target = new ProcessConfiguration("app.exe");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(wrapped.TargetFilePath).IsEqualTo("/usr/bin/sudo");
        // The full token sequence comes first so a failure shows the actual value.
        await Assert.That(string.Join(" | ", wrapped.ArgumentList))
            .IsEqualTo("-u | nobody | app.exe");
        await Assert.That(wrapped.ArgumentList.Count).IsEqualTo(3);
        await Assert.That(wrapped.ArgumentList[0]).IsEqualTo("-u");
        await Assert.That(wrapped.ArgumentList[1]).IsEqualTo("nobody");
        await Assert.That(wrapped.ArgumentList[2]).IsEqualTo("app.exe");
    }

    [Test]
    public async Task CreateRunnerConfiguration_NonShell_TargetArgumentList_PreservedVerbatim()
    {
        // A non-shell runner does not re-parse its arguments, so each target
        // ArgumentList entry must reach the composed result as ONE token — including
        // an entry that contains a space. Splitting it would change the caller's value.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = new ProcessConfiguration("sudo");
        ProcessConfiguration target = new ProcessConfiguration("app.exe")
        {
            ArgumentList = ["--flag", "value with space"]
        };

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(string.Join(" | ", wrapped.ArgumentList))
            .IsEqualTo("app.exe | --flag | value with space");
        await Assert.That(wrapped.ArgumentList.Count).IsEqualTo(3);
        await Assert.That(wrapped.ArgumentList[1]).IsEqualTo("--flag");
        await Assert.That(wrapped.ArgumentList[2]).IsEqualTo("value with space");
    }

    [Test]
    public async Task CreateRunnerConfiguration_NonShell_RunnerArgumentList_TakesPrecedence()
    {
        // When both forms are supplied on the runner, ArgumentList wins per the
        // documented precedence contract; the legacy "-u root" must be ignored.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = new ProcessConfiguration("sudo")
        {
            Arguments = "-u root",
            ArgumentList = ["-u", "nobody"]
        };
        ProcessConfiguration target = new ProcessConfiguration("app.exe");

        ProcessConfiguration wrapped = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(string.Join(" | ", wrapped.ArgumentList))
            .IsEqualTo("-u | nobody | app.exe");
        await Assert.That(wrapped.ArgumentList.Count).IsEqualTo(3);
        await Assert.That(wrapped.ArgumentList[0]).IsEqualTo("-u");
        await Assert.That(wrapped.ArgumentList[1]).IsEqualTo("nobody");
        await Assert.That(wrapped.ArgumentList[2]).IsEqualTo("app.exe");
    }

    [Test]
    public async Task CreateRunnerConfiguration_PowerShell_RunnerArgumentList_PrecedesScript()
    {
        // ShellRewriter's PowerShell composition places tokenised runner switches before
        // the single shell-escaped script entry (AddRange(runnerArgList), then Add(script)).
        // The factory forwards the runner's ArgumentList verbatim as those leading tokens,
        // ignoring the legacy Arguments string when the list is non-empty.
        IRunnerConfigurationFactory factory = new RunnerConfigurationFactory();
        ProcessConfiguration runner = new ProcessConfiguration("pwsh.exe")
        {
            ArgumentList = ["-NoProfile", "-NonInteractive", "-Command"]
        };
        ProcessConfiguration target = BuildConfig("app.exe", "arg1");

        ProcessConfiguration result = factory.CreateRunnerConfiguration(target, runner);

        await Assert.That(result.Arguments).IsEqualTo(string.Empty);
        await Assert.That(string.Join(" | ", result.ArgumentList))
            .IsEqualTo("-NoProfile | -NonInteractive | -Command | & \"app.exe\" arg1");
        await Assert.That(result.ArgumentList.Count).IsEqualTo(4);
        await Assert.That(result.ArgumentList[0]).IsEqualTo("-NoProfile");
        await Assert.That(result.ArgumentList[1]).IsEqualTo("-NonInteractive");
        await Assert.That(result.ArgumentList[2]).IsEqualTo("-Command");
        await Assert.That(result.ArgumentList[^1]).Contains("app.exe");
    }

    /// <summary>
    ///     Creates a benign batch fixture that echoes its received arguments via
    ///     <c>%*</c>. The expansion re-parses composed argument text at execution
    ///     time, which is where a composed command's metacharacter escaping meets
    ///     one further parse layer beyond the runner's own.
    /// </summary>
    private static string CreateBatchFixture()
    {
        string batchPath = Path.Combine(MarkerDir, $"benign_args_echo_{Guid.NewGuid():N}.bat");
        File.WriteAllText(batchPath, "@echo off\r\necho BATCHOK %*\r\n");
        return batchPath;
    }

    private static void SkipTestIfNotWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new SkipTestException("This test requires Windows (cmd.exe).");
    }

    private static void SkipTestIfNull(string? value, string reason)
    {
        if (value is null)
            throw new SkipTestException(reason);
    }
}
