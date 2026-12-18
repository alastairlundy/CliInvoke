# Changelog

All notable changes to CliInvoke are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project
adheres to [Semantic Versioning](https://semver.org/).

> For releases prior to 2.0, see [CHANGELOG-archive.md](CHANGELOG-archive.md).

## [3.3.0-alpha.1] - 2026-12-18

### Added
- `ProcessConfiguration.NullStandardHandles` (net11.0 only). Setting it to `true` connects the child's standard input, output, and error to the null device. Standard input reads as empty input with an immediate end of file, and stdout and stderr go nowhere, so nothing holds the launcher's pipes. The option is init-only, defaults to `false`, and remains absent from the `net10.0` build, where code that sets it fails to compile.
- Construction throws `ArgumentException` when `NullStandardHandles` is combined with `OutputRedirection`, `RedirectStandardInput`, a non-null `StandardInput`, or `UseShellExecution`. `CliRun.RunBufferedAsync` is therefore incompatible because buffered capture needs redirected output. The `CliRun.FireAndForget` and `CliRun.RunAsync` string-argument overloads accept a named `nullStandardHandles` argument on net11.0. Callers can also set the property on a constructed `ProcessConfiguration` and pass it to `CliRun.FireAndForget`.
- Configuration rewriting preserves the flag. `ProcessConfigurationBuilder` seeds and emits `NullStandardHandles` (net11.0-only `SetNullStandardHandles` on `IProcessConfigurationBuilder`), so shell middleware and `IRunnerConfigurationFactory` keep the option. Buffered-mode middleware derivation that forces output redirection throws `ArgumentException` instead of dropping it.
- `Equals` and `GetHashCode` include `NullStandardHandles`.

### Docs
- The configuration guide documents the option's semantics, net11.0 availability, and contradiction rules. The guarded-execution guide documents the pipe-hold hazard, where a fire-and-forget child inheriting the launcher's handles blocks downstream end of file until it exits, and points to this option as the fix.

## [3.2.1] - 2026-12-11

### Added
- `IFilePathResolver.ResolveFilePath(string, string?)` accepts an explicit base directory for the single-level, non-recursive fallback. The default interface implementation ignores the base directory and delegates to `ResolveFilePath(string)`. Existing resolvers keep their behavior. `FilePathResolver` and `CachingFilePathResolver` implement the overload, and `ExternalProcessFactory` passes `ProcessConfiguration.WorkingDirectoryPath` through it so a target name with no directory component resolves from the configured working directory. PATH lookup still runs first.
- `UseLogging(Func<string?, string>?)` accepts a caller-supplied redactor. `AddCliInvoke` also resolves an optional `Func<string?, string>` from the container and passes it to `LoggingMiddleware`, so a central redactor such as Microsoft's `Microsoft.Extensions.Compliance.Redaction` can be registered in DI.

### Changed
- `ProcessConfiguration.GetHashCode` now includes `UseShellExecution`, `RedirectStandardInput`, and `OutputRedirection`, matching the fields already used by `Equals`. Configurations differing only in these flags could previously share a hash bucket.
- `ProcessConfiguration.ArgumentList` accepts a single empty-string entry. A one-element list containing `""` previously threw `ArgumentException`; entries are still checked for `null`.
- `OutputTruncationMiddleware` writes the smaller of an existing `MaxBufferedOutputBytes` cap and `TruncationOptions.MaxBytes` instead of overwriting a cap already set on the invocation.
- `CachingFilePathResolver` keys cache entries on the target, PATH, the current working directory, and an explicit base directory. Changing any of those inputs produces a new key, while each hit still verifies the cached path with `File.Exists`.
- `CachingFilePathResolverOptions.Default` and `ShellMiddlewareOptions.Default` return a fresh instance on each access instead of a shared mutable instance. Callers set `ShellMiddlewareOptions.WindowCreation` and `UseShellExecution` in an object initializer because both properties are `init`-only.
- `LoggingMiddleware` logs `ArgumentList` when it is populated, matching what the process receives; the `Arguments` string is used only when the list is empty. Captured stdout and stderr lines are split on both CR and LF, so children using a line separator other than the host's still log each line.
- `RunnerConfigurationFactory` identifies shell runners by exact file name with the extension removed, compared case-insensitively. A substring match previously made a directory named `pwsh-wrapper` or a file named `pwsh-wrapper.exe` look like a PowerShell runner.
- Updated Microsoft.Extensions.DependencyInjection.Abstractions, Microsoft.Extensions.Logging.Abstractions, and Microsoft.Extensions.Caching.Memory from 11.0.0 to 11.0.1; Meziantou.Analyzer from 3.0.341 to 3.0.346 in src and 3.0.344 in tests; TUnit from 1.87.12 to 1.90.4; and added System.Text.Json 11.0.1 to the test packages. The examples use CliInvoke 3.2.1, System.CommandLine 3.0.1, and Microsoft.Extensions.DependencyInjection 11.0.1.

### Fixed
- `ExternalProcess.Start`, both `StartAsync` overloads, `SuspendProcess`, `ResumeProcess`, and `Kill` throw `ObjectDisposedException` after disposal instead of acting on a disposed wrapper.
- A `Started` subscriber that throws now terminates the child it just started before the exception propagates, so a failed subscriber cannot leave a process running without a handle to stop it. Exceptions from `Exited` subscribers are absorbed because the event fires on a thread-pool callback where an escaping exception could terminate the host.
- `ProcessWrapper` closes the cached stdin writer, falling back to `StandardInput`, in a `finally` block so the child receives EOF even when it exits during the copy.
- `PathEnvironmentVariable.EnumerateDirectories` preserves PATH entries that are filesystem roots. Trailing separators were previously trimmed from `/` and `C:\`, turning them into the empty string and a drive-relative path.
- `FilePathResolver` converts `DirectoryNotFoundException` and `PathTooLongException` from a relative target naming a missing directory into `FileNotFoundException`, matching the documented resolution contract. Directory inference no longer uses a broad catch and a bare `throw new Exception()`.
- `RetryMiddleware` restores the caller's standard-input stream position when the retry loop ends, whether on success, exhausted attempts, or an exception. It no longer leaves the stream at the end. Cancellation of the backoff delay now surfaces as `CliInvokeCanceledException` with the original `OperationCanceledException` as its inner exception, and it does not consume a retry attempt.
- Logging redaction recognizes `:` as a separator alongside whitespace and `=`, and redacts values of one character or more, including values starting with `-`.
- `ProcessInvoker`'s constructor throws `ArgumentNullException` when `externalProcessFactory` is null.
- `WindowsProcessControlAdapter` disposes the `Process` handle it opens for a by-ID lookup on every exit path, including a thread-enumeration failure.

### Docs
- `site/docs/guides/stdin-piping.md` documents that stdin is piped at most once per process and shows the two valid compositions: `StartAsync` then `CaptureBufferedResultAsync`, and `Start` then `CaptureBufferedResultAsync`.
- `site/docs/guides/troubleshooting.md` corrects the stdin-encoding advice to say that CliInvoke copies bytes from the `StreamWriter.BaseStream` at its current position. Callers must write and flush before invoking and rewind the stream afterwards.
- `site/docs/guides/middleware.md` updates the `UseLogging` redactor guidance and the runner-identification rules.
- XML documentation added for the new resolver overload, the redactor APIs, `IExternalProcess` disposal and event-fault contracts, `Create`'s `suppressExceptions` behavior, and `ArgumentsSpec` collection-appending rules.

## [3.2.0] - 2026-11-26

### Added
- All three packages (`CliInvoke.Core`, `CliInvoke`, `CliInvoke.Specializations`) now multi-target `net10.0` and `net11.0`, shipping assets for both frameworks. `tests/CliInvoke.Tests` runs both legs; the Specializations tests stay on `net10.0`. Building from source now requires the .NET 11 SDK (`global.json` pins `11.0.100-rc.2`, CI installs `11.0.100`); the `net10.0` test leg still needs a .NET 10 runtime.
- On the `net11.0` leg, Windows and macOS children start suspended (`ProcessStartInfo.StartSuspended`) so a configured `ProcessResourcePolicy` is applied before the child first runs; Linux and FreeBSD keep the previous behaviour (the runtime rejects suspended start there). If resuming a creation-suspended child fails for a reason other than the child already having exited, the child is forceful-exited and the failure propagates from `Start`/`StartAsync` instead of leaving it suspended forever.
- Guarded-execution guide (`site/docs/guides/guarded-execution.md`): failure-mode-organised reference mapping hangs, runaway output, ignored exit codes, and secret leaks onto CliInvoke's timeout, cancellation, and exit-configuration guards, for automation and agent harnesses.
- OpenTelemetry middleware recipe (`site/docs/guides/opentelemetry-middleware.md`): a ~30-line `IProcessMiddleware` sample emitting one `ActivitySource` span per invocation (exit code, duration, canceled, mode), with registration and OTLP listener snippets. Spans deliberately carry no output content or raw arguments.
- **Timeout and cancellation exceptions carry child-process diagnostics.** When an invocation times out or is cancelled and the exit configuration lets the exception propagate, CliInvoke now throws `CliInvokeTimeoutException` or `CliInvokeCanceledException` instead of the bare `OperationCanceledException` it surfaced before, exposing `ProcessId`, `Elapsed`, and a `ProcessDiagnostic` snapshot taken at the throw site (exit state and exit code, thread states, and the `net11.0` `StartSuspended` flag) so callers and CI logs can distinguish a cold-start stall, a suspended-start race, and a genuine deadlock. Both types derive from `OperationCanceledException`, the framework exception they replace, because a timeout is implemented as cancellation of the wait. Existing `catch (OperationCanceledException)` handlers keep working for timer-driven timeouts with `CancellationThrowsException` enabled as well as for caller-requested cancellations; catch the concrete `CliInvokeTimeoutException` to tell a timeout apart from a cancellation. `CliInvokeTimeoutException` deliberately does **not** derive from `TimeoutException`. C# single inheritance cannot make one exception type match both `catch (OperationCanceledException)` and `catch (TimeoutException)`, and the cancellation contract is the one the troubleshooting guide, the `CaptureBufferedResultAsync` docs, and every released version already honour.

### Changed
- **`ShellInformation` equality now uses the platform path comparison for its shell path.** Matching `ProcessResult` and `ProcessConfiguration`: `OrdinalIgnoreCase` on Windows, `Ordinal` elsewhere, with matching hash codes. On Unix-like systems, shell paths differing only by case were previously considered equal despite being distinct files on case-sensitive filesystems; they now compare unequal. Windows behavior is unchanged, and `ShellInformation.Equals`' XML docs state the comparison.
- **Buffered output capture is allocation-lighter.** The `ExecuteBufferedAsync` capture path no longer makes an intermediate `ToArray()` full-copy before decoding: the uncapped path decodes straight from the acquired buffer, and the truncation-capped path builds its final string with a single non-flush decoder pass and `string.Create` instead of `ToArray()` plus a `char[]` intermediate (the earlier capped path copied the output three times; it now copies once, into the returned string itself). The 8 KB stream-transfer buffers are rented from `ArrayPool<byte>` instead of being heap-allocated per invocation (previously ~16 KB of `byte[]` per capture at steady state). Measured with BenchmarkDotNet's `MemoryDiagnoser` (.NET 10, in-memory capture loop isolated from process spawn): allocation per invocation drops from 14.6 KB to 5.1 KB (-65%) on a 1 KB truncated capture, from 7.7 KB to 6.6 KB (-14%) on a 1 KB uncapped capture, and from 886 KB to 501 KB (-43%) on a 256 KB capture truncated at half the payload, with capture time ~1.4-1.8x faster on the same scenarios. Decode semantics are unchanged. Output is byte-for-byte identical (same flush-less decoder state handling, including the clean dropping of multibyte sequences straddling a truncation boundary), verified across cap values at and around the 8 KB buffer boundary and randomized truncation points. Gains scale with invocation rate and output size; a single small invocation is dominated by process-spawn cost.
- **`CommonValidationRules<T>.RequiresAllowedExitCode` rejects a null `exitCodes` array eagerly.** A `null` array previously threw `NullReferenceException` from inside the returned predicate on the first result evaluation; it now throws `ArgumentNullException` at rule creation, matching the already-guarded `ExitCodeIsOneOf(params)` middleware-wrapped path. **This is the only behavior-visible change from this train's performance pass. Consumers that caught `NullReferenceException` from these rule predicates when a result was checked must now catch `ArgumentNullException` at rule creation instead.** Rule evaluation also allocates less. A plain `foreach` over the captured codes replaces the `Any(...)` LINQ enumerator and delegate, `RequiresExitCodeZero` is memoized in a static field so each property read shares one delegate instead of allocating a fresh closure, and a one-closure-per-rule allocation remains (required by the `Func<TProcessResult?, bool>` contract).
- **Minor allocation trims.** The Unix signal-number map (`UnixProcessControlAdapter._signalByNumber`) is now a `FrozenDictionary` (built once, never mutated; faster lookups than the previous `Dictionary`). `PathEnvironmentVariable.EnumerateDirectories` hoists the user-profile folder lookup out of its per-PATH-entry lambda so it is computed once per enumeration instead of once per entry. No public API change.
- **Validation rule predicates are nullability-honest.** `ValidationRule`'s predicate, the `CommonValidationRules<T>` factory delegates, and the `ProcessResultValidator(Func[])`/`AddValidationRules` signatures are now `Func<TProcessResult?, bool>`. Post-exit validation adapters deliberately feed a `null` result to buffered-text rules when the invocation ran unbuffered (documented, tested behaviour) that the previous signatures hid from the compiler. The null-input contract is now compiler-enforced and each rule's null semantics are documented (`null` passes the standard-error-empty rule, fails exit-code and standard-output-match rules). Erased CLR signatures are unchanged, so compiled consumers keep binding; source consumers see the contract. The `CliRun` invocation API is untouched.
- **Environment-variable surfaces now express removals in the type system.** `ProcessConfiguration.EnvironmentVariables` and the `EnvironmentVariablesSpec` set methods (`SetPair`, `SetEnumerable`, `SetDictionary`, `SetReadOnlyDictionary`, plus the `PowershellProcessConfiguration`/`CmdProcessConfiguration` `environmentVariables` parameters) now carry `string?` values: a null value is the documented variable-removal signal (the variable is absent from the child's environment instead of inherited from the parent), matching the BCL null semantics of `ProcessStartInfo.Environment` that the launch path already applied. Nullability annotations are erased, so the CLR signatures are unchanged and compiled consumers keep binding. Source recompilation can produce CS8619/CS8620 when existing non-nullable dictionary or `KeyValuePair` enumerable declarations are passed to the changed APIs. Projects that treat nullable warnings as errors must update those declarations to `string?`. `SetPair`/`SetEnumerable` no longer throw `ArgumentNullException` for a null value (empty-string values still set an empty value, not a removal), and `FromProcessStartInfo` now carries null-valued `ProcessStartInfo.Environment` entries over as removals instead of dropping them, removing that documented lossy conversion edge.
- **`CliRun.FireAndForget(ProcessConfiguration)` fails fast on redirected configurations.** Enabling `OutputRedirection` or `RedirectStandardInput` now throws `ArgumentException` before start. The process handle is disposed immediately after launch, so nobody drains the pipes and the child would hang or fail silently. Use `RunAsync`/`RunBufferedAsync` for output. The string-arguments overload forces output redirection off and is safe.
- **`ProcessExitConfigurationCreationExtensions.Default` now matches the constructor default.** `Default` is `new ProcessExitConfiguration()` (allows unexpected-exit exceptions) instead of aliasing `CreateGraceful()` (suppresses them). Use `CreateGraceful()` when you want timeouts and cancellations to return a `Canceled` result instead of throwing.
- **`ExternalProcess` resolves `TargetFilePath` once, at construction.** An unresolvable path now throws `FileNotFoundException` at construction rather than at `Start`/`StartAsync`, and repeated starts reuse the resolved path instead of re-resolving.
- **Retry middleware replays standard input correctly.** `RetryMiddleware` rewinds a seekable standard-input stream (`Position = 0`) before every retry attempt after the first, instead of silently replaying an empty, already-consumed stream. A non-seekable stdin source throws `InvalidOperationException` at the moment a retry would occur. The replay contract is documented on `UseRetryPolicy`/`RetryOptions`.
- **`LoggingMiddleware` logs `ArgumentList` when the argument string is empty.** Shell-wrapped and `ArgumentList`-based invocations no longer log blank arguments; the display string still passes through the `Sanitize` redactor.
- **`ProcessResult` and `BufferedProcessResult` equality now uses the platform path comparison for `ExecutedFilePath`.** `Equals` compares the path with `OrdinalIgnoreCase` on Windows (where file-system paths are case-insensitive) and `Ordinal` elsewhere, matching `ProcessConfiguration`'s path comparison. `GetHashCode` uses the matching platform-aware path hash, so two results whose paths differ only by casing now compare equal on Windows (previously ordinal everywhere).
- **`ProcessConfiguration.Equals` is faster and order-independent for environment variables.** Environment-variable snapshots are compared by count plus per-key ordinal lookup instead of a pairwise `SequenceEqual` over the sorted pairs (same order-independent result, less work, no per-pair boxing). String comparisons in the `Equals`/`GetHashCode` paths are now explicitly ordinal (analyzer-driven; no behaviour change).
- **`Polyfill` moved from `CliInvoke.Core` to `CliInvoke`**, and the `CliInvoke` package adopts `Squash` build-time trimming.
- The `net11.0` leg uses the new .NET 11 `Process` APIs (`Process.Signal`, `TryWaitForExitStatus`, `TryGetProcessById`) at the platform control-adapter sites; the `net10.0` leg is unchanged.
- **Updated Microsoft.Extensions dependencies from 10.0.13 to 10.0.14** (`Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Caching.Memory`); the examples now reference the stable CliInvoke 3.1.0 packages and System.CommandLine 2.0.14.
- **Build analysis hardened.** Meziantou.Analyzer is referenced from all three src packages and the test projects via CPM, and the MA0004 rule (a missing `ConfigureAwait`) is now a build error in `src/` and `tests/`; `scripts/guard-configureawait.sh` remains the CI backstop. CONTRIBUTING.md documents the coding standard, the ConfigureAwait policy, and contribution-licensing terms.
- README now leads with outcome-oriented framing, and the NuGet package descriptions and tags for all three packages were rewritten so search results carry the searched words.
- **`ProcessConfigurationBuilder.Build()` now throws `InvalidOperationException` for the shell-plus-stdin conflict.** Enabling `UseShellExecution` while redirecting standard input (or supplying a `StandardInput` writer) previously threw `ArgumentException`. `Build()` takes no parameters, so the conflict is builder state, not a bad argument. Consumers that catch `ArgumentException` from `Build()` must switch to `InvalidOperationException`.
- **Argument exceptions now name the offending parameter.** `ArgumentException`, `ArgumentOutOfRangeException`, and `ArgumentNullException` throws across `ArgumentsSpec`, `EnvironmentVariablesSpec`, `ProcessResourcePolicy`, `ProcessResourcePolicySpec`, `ProcessTimeoutPolicy`, and `BaseProcessControlAdapter` now pass a parameter name, so `ParamName` points at the real method parameter instead of a nested member or loop variable, and messages gain the standard `(Parameter 'x')` suffix.
- **Locking uses `System.Threading.Lock`.** `ExternalProcess` and `ProcessWrapper` guard their lifecycle state with `System.Threading.Lock` instead of `object` locks. Mutual-exclusion semantics are unchanged; uncontended acquisition is faster. No public API change.

### Fixed
- Raw-mode invocations no longer deadlock on chatty children when the configuration enables `OutputRedirection`. `ProcessInvocationPipeline` now forces redirection off for `InvocationMode.Raw` before the process starts (a faithful member-wise copy, the caller's configuration is untouched), so the child inherits the parent's handles instead of writing to a pipe nobody drains. This is the same protective normalization the shell middleware already applied, now applied pipeline-wide. Observable: in Raw mode children see console handles instead of pipes; nothing readable is lost because no public Raw API exposes output. Use `RunBufferedAsync`/`ExecuteBufferedAsync` to capture output. Direct `IExternalProcess` users still bypass the pipeline. See the new hazard remarks on `WaitForExitOrTimeoutAsync`.
- Buffered cancellation is deterministic under `CancellationThrowsException=false`. A drain-side `OperationCanceledException` in `CaptureBufferedResultAsync` no longer escapes: it is absorbed under the same guard as the stdin clause, returning a normal `BufferedProcessResult` with `Canceled=true` and empty captured output. When the knob is `true`, nothing from the cancellation machinery is absorbed and the `OperationCanceledException` propagates deterministically whether it surfaces from the wait or the drain.
- Wait paths wait for actual process exit after a forceful kill. `ForcefulExit` returns before the OS has reaped the child, so reading `ExitCode` immediately after a kill-timed-out wait could throw "process must exit before requested information can be determined". The wait paths now poll (bounded at 5 seconds, re-issuing the kill if needed) before returning.
- `AllowExceptionsIfUnexpected` no longer swallows genuine failures that happen to resolve near a timeout. Only an `OperationCanceledException` raised within 1 second of the expected exit time (an on-time timeout from CliInvoke's own cancellation machinery) is swallowed; non-cancellation exceptions (I/O errors, access violations, and the like) always propagate regardless of timing.
- Null environment-variable values are honoured as BCL variable removal instead of being silently dropped; empty-string values remain a valid way to clear a variable, and the `ProcessConfiguration.EnvironmentVariables` docs state both contracts.
- `ProcessResult.Signal` is correct on the `net11.0` Unix leg. The runtime's `TryWaitForExitStatus` delivers the terminating signal as a raw positive native number (WTERMSIG), which never equals the negative BCL `PosixSignal` members; raw numbers are now converted through the platform signal-number mapping before the SIGKILL and undefined-value filters, preserving SIGKILL-to-null and unknown-signal-to-null.
- Timer-driven timeouts are classified on the same monotonic clock the kill timer fires against, so they can no longer surface as `CliInvokeCanceledException` instead of `CliInvokeTimeoutException`. `CancellationHelper` derived the expected exit deadline from `DateTime.UtcNow` while `CancelAfter`/`Task.Delay` fire against `Environment.TickCount64`; a kill timer that fired marginally ahead of the wall clock (dotnet/runtime#100455, closed as by-design) classified the on-time timeout as `NotKnown`, which, with `CancellationThrowsException` enabled, wrapped it as the cancellation type rather than the timeout type (the Ubuntu CI failure of `Buffered_TimerTimeout_WithCancellationThrowsException_PropagatesOperationCanceled`). Deadlines and observations now use `Environment.TickCount64` throughout the wait paths; under the default `AllowExceptionsIfUnexpected` swallow path the same race also reported `BufferedProcessResult.Canceled=false` for a timer kill, which now reports `true`.
- Resource-policy setters no longer fail the caller's spawn when a fast-exiting child is mid-termination. `BaseProcessControlAdapter.SetResourcePolicy` treats setter failures during the exit transition as benign, short-circuits once the child reports exited (applying policy to a terminated child is a no-op, not a `Win32Exception`), and reads exit state from the child's exit status instead of a 5 ms timed wait.
- `OnStarted` always resumes the child, including when `HasExited` is already true, and resumes threads from the held process handle instead of a by-ID lookup that skips terminating children. A resume failure on a child whose handle has not signaled yet now forceful-exits the child, so no child is left suspended forever holding its PID.

### Docs
- XML documentation now states the eager `ArgumentNullException` contract for `CommonValidationRules<T>.RequiresAllowedExitCode` and the post-exit validation `ExitCodeIsOneOf(params)` wrapper (`PostExitValidation.cs`), matching the null-array behavior change above.
- Troubleshooting guide: new "Child Output Encoding (Mojibake)" section covering the UTF-8 output-decoding default, with detection steps and code samples for overriding encodings on legacy Windows OEM/ANSI children. Documentation only; no behavior change.
- SECURITY.md support table reworked: 3.1 gets features, bug fixes, and security fixes; 3.0 and 2.11 are security-fixes-only until December 1st 2026; 2.10 and older are end-of-life (ended October 14th 2026).
- Public XML documentation pass across `src/`: empty `<summary>`/`<param>`/`<returns>` stubs on `IProcessConfigurationBuilder`, `InvocationMode`, `ProcessTimeoutPolicy`, `ProcessExceptionInfo`, and others filled with real descriptions; duplicate and restating comments collapsed to a single copy; grammar and legibility fixes in `CliRun` overloads, `MiddlewareContext`, and `DefaultShellMiddleware`.
- CONTRIBUTING.md now spells out the required coding standard (`src/.editorconfig`), the `ConfigureAwait` policy and its analyzer/CI enforcement, the test-everywhere expectation (Windows, macOS, Linux), and the contribution-licensing terms.
- THIRD_PARTY_NOTICES.txt: corrected the DotExtensions attribution path after `PathEnvironmentVariable` moved from `CliInvoke.Core` to `CliInvoke` (`CliInvoke.Core.Internal.IO` -> `CliInvoke.Internal.IO`).

## [3.1.3] - 2026-11-26

### Fixed
- Resource-policy setters no longer fail the launch when the child process exits first. When a child process exits while `BaseProcessControlAdapter.SetResourcePolicy` is still running, the setter treats that failure as harmless and stops trying once the child process reports it has exited, because setting a policy on a process that has already exited does nothing. It reads the exit state from the child process's exit status instead of waiting 5 ms and checking again. (Backport of the same fix landing in 3.2.0.)
- `OnStarted` always resumes the child process. It resumes a child process whose `HasExited` is already true, and it resumes threads through the process handle it holds instead of looking the process up by ID, which skips processes that are terminating. When a resume fails and the child process has not exited yet, CliInvoke kills the child process, so no suspended child process is left behind. (Backport of the same fix landing in 3.2.0.)
- The resume-failure handler in `OnStarted` catches `InvalidOperationException` and `Win32Exception` instead of `Exception`. Any other failure in the resume path now reaches the caller instead of causing a kill and a rethrow. `ObjectDisposedException` derives from `InvalidOperationException`, so a released handle stays covered. (Backport of the same fix landing in 3.2.0.)

## [3.1.2] - 2026-11-23
- Addressed the cmd.exe command-injection security advisory [GHSA-wx65-9pfv-4xx5](https://github.com/alastairlundy/CliInvoke/security/advisories/GHSA-wx65-9pfv-4xx5).
- Tightened argument validation for cmd runner compositions.
- Hardened metacharacter escapes in the cmd composition path.
- Runner identification now matches shell runners by exact file name.

## [3.1.1] - 2026-11-16

### Changed
* Updated Microsoft.Extensions.DependencyInjection.Abstractions version from 10.0.13 to 10.0.15
* Updated Microsoft.Extensions.Logging.Abstractions version from 10.0.13 to 10.0.15
* Fixed an issue where a `ProcessResult`'s Cancellation Reason incorrectly classified timeouts
* Improved cancellation helper robustness
* Addressed some warnings

## [3.1.0] - 2026-10-19

### Added
- Windows command-line length pre-start check. When the assembled command line exceeds the Windows `CreateProcess` limit (~32,767 characters), an `ArgumentException` is thrown before start against the resolved absolute executable path, instead of the cryptic Win32 error 206. Skipped when `UseShellExecute` is enabled.
- Result ergonomics: `ProcessResult.ToString()` in bracketed diagnostic form (`[ExitCode=N, Path=..., Runtime=...]`); `BufferedProcessResult.ToString()` with output-length indicators and `Truncated=true` when truncated; `BufferedProcessResult.Deconstruct(out int exitCode, out string stdout, out string stderr)`; `IsExitCodeZero()` and `EnsureExitCodeZero()` extensions on `ProcessResult`; and lazy `EnumerateOutputLines()` / `EnumerateErrorLines()` extensions on `BufferedProcessResult`.
- Result-ergonomics guide (`site/docs/guides/results.md`) and stdin piping guide (`site/docs/guides/stdin-piping.md`).

### Changed
- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.12 to 10.0.13.
- Updated internal Polyfill version from 11.4.0 to 11.4.5.
- **`ShellArgumentEscaper` is now `internal`.** Compose shell commands through the public middleware (`UseCmd()` / `UsePowerShell()`), not internal composition types.
- **Start-failure exceptions map to their natural .NET types.** Known Win32 codes map to `FileNotFoundException` (2/3), `UnauthorizedAccessException` (5), and `BadImageFormatException` (193). Everything else rethrows the original `Win32Exception` with `NativeErrorCode` intact, replacing the old catch-all `UnauthorizedAccessException`. Callers handling arbitrary start failures should catch `Win32Exception`.
- **`ProcessConfiguration` derivation goes through one internal hook.** The six hand-copied derivation sites (three Specializations shell middleware, three `ShellRewriter` branches) now call `ProcessConfigurationDerivation.Derive`, which seeds a builder from the source config, applies a delta, and builds. A newly added member can no longer be missed by one copy site. No public API change.
- **`RetryConditions.ExitCodeZero()` renamed to `NonZeroExitCode()`.** The old name described the opposite of the behavior; the classifier retries on non-zero exit codes. Behavior unchanged; update call sites of the pre-release name.
- The `WithValidationRules` and `WithMaxBufferedOutputBytes` extension methods share one private copy routine instead of duplicated property-copy blocks.
- ADR-0001 now justifies the derivation-hook usage under the existing CliInvoke to CliInvoke.Specializations IVT grant; no new grant. The two packages ship in lockstep this train because Specializations reads the internal hook.

### Deprecated
- `PowershellProcessConfiguration` and `CmdProcessConfiguration`, marked `[Obsolete]`; both are removed in 4.0. Use plain `ProcessConfiguration` with `UsePowerShell()` / `UseCmd()` middleware.

### Fixed
- Stdin is delivered correctly end to end: the pipeline pipes `ProcessConfiguration.StandardInput` in both Raw and Buffered modes (previously the child received nothing), and the one-call bypass path closes the child's stdin write end on every exit path so stdin-reading children get end-of-file and no longer hang. `ProcessWrapper` caches the writer at start (stdin property access throws after exit on .NET 10 for fast-exiting children) and closes it in a `finally` after each copy. `StartAsync`/`CaptureBufferedResultAsync` absorb broken-pipe faults caused by the library's own kill, while genuine source-stream read errors propagate. `IExternalProcess.StartAsync(configuration, ct)` now honors `RedirectStandardInput` like the instance overloads; a configured writer with redirection disabled is a no-op in every path.
- **`StartAsync(CancellationToken)` returns at launch again.** It had regressed into waiting for exit, which also kept Raw-mode timeouts from ever firing mid-run. Callers relying on the accidental wait must now call `WaitForExitOrTimeoutAsync` or `CaptureBufferedResultAsync` explicitly. `Start()` and `CliRun.FireAndForget` remain no-pipe by design; see the stdin piping guide.
- Environment variables, user credentials, and the administrator verb reach the process that actually starts. `BaseProcessControlAdapter.ApplyConfiguration` overwrote `process.StartInfo` after the adapter had written those three onto the original instance, silently discarding them in every invocation pattern. A buffered run test asserts the environment variable arrives.
- Unix suspend/resume signals corrected on macOS and FreeBSD: `SIGCONT` is 19 there and `SIGSTOP` is 17, not the Linux values. macOS children were stopped and never resumed on every start; FreeBSD suspend and resume were inverted. The exit-code-to-`PosixSignal` mapping (`ProcessResult.Signal`) is platform-aware too.
- The default `ProcessResourcePolicy` affinity mask selects every logical processor. The old `2 * Environment.ProcessorCount - 1` formula pinned an 8-core machine to cores 0-3; the new `(1 << Environment.ProcessorCount) - 1` matches the constructor's own validation.
- Graceful cancellation is deterministic: interrupt-task faults are always observed, `OperationCanceledException` surfaces exactly when `CancellationThrowsException` is set (never when false), the knob itself is honoured instead of dead, and the forceful-timeout wait disposes its linked `CancellationTokenSource` even when the token is already cancelled, so the registration no longer leaks. `ProcessTimeoutPolicy.Enabled = false` now enforces no timeout in all three waits instead of arming the kill timer anyway.
- `ShellDetector` fixes: the Unix `ps` probe runs through `sh -c` so `$$` expands, Unix version parsing keeps the dots (5.9 no longer parses as 59.0), Windows `pwsh` detection runs non-interactively instead of starting a REPL that blocked until timeout, and the documented `cmd` fallback is reachable via defensive banner parsing.
- `DefaultShellMiddleware` no longer recurses infinitely when shell-detection probes re-enter a chain containing the default-shell middleware, and `UseDefaultShell()` wraps PowerShell with the same safe switch set as `UsePowerShell()` (`-NoProfile -NonInteractive -Command`), so profile scripts cannot run or block. A conditional middleware's sub-chain no longer leaks its `MiddlewareContext` into the outer chain.
- `MiddlewareContext.Next` invokes only the next middleware and the rest of the chain (previously the composed chain head, causing unbounded recursion). `ProcessMiddlewareBuilder.Build()` preserves registration order across registration styles instead of running all direct instances before all type-based entries.
- Try* convention restored: `MiddlewareItems.TryGet<T>` returns `false` for any failed lookup (a type mismatch previously threw `InvalidOperationException`) and `CachingFilePathResolver.TryResolveFilePath` resolves null/whitespace input and inner-resolver faults to `false`, with `ResolveFilePath` throwing the documented `ArgumentException` for null input.
- `ProcessExceptionInfo<TProcessResult>.Dispose()` no longer disposes the caller-owned `UserCredential` it exposes.
- `FromProcessStartInfo` preserves stdin redirection and a non-empty `ArgumentList` (taking precedence over the raw `Arguments` string, as the pipeline treats the list), and accepts empty-string environment values, which are a valid way to clear a variable; keys must be non-null and non-empty.
- `StdoutMatches()` and `StderrIsEmpty()` validators honor inner-rule semantics for non-buffered results instead of force-failing every Raw invocation.
- `AddCliInvoke` registers `IProcessConfigurationBuilder` as a blank-builder factory; the old by-type mapping threw on every `GetService` because the builder's only constructor requires a target path the container cannot supply.
- `ProcessResult.ExitTime` is set under a lock on every confirmed-exit path, including kills, so a wait never returns a default timestamp with a bogus negative `RuntimeDuration`.
- Rooted paths in `FilePathResolver.ResolveFilePath` are validated for existence and throw `FileNotFoundException` like relative paths, matching the `IFilePathResolver` contract.
- Static `BufferedProcessResult.Equals(null, ...)` no longer throws a `NullReferenceException`; it is null-safe like the `ProcessResult` equivalent.
- `GetFirstOutputLine()` splits on `Environment.NewLine` only, matching the other line APIs.
- `WithMaxBufferedOutputBytes(config, null)` clears the source cap so an explicit `null` means unbounded output; omitting the argument still inherits it.
- XML docs corrected: invoker invoke paths throw `ProcessValidationException`, not `ProcessNotSuccessfulException`; `WaitForExitOrTimeoutAsync` does not return a "buffered" result; disposal docs say four IDisposable types, not three.
- Stub-based stdin contract tests pin the close and fault rules without spawning real processes, and escaper fuzz tests cover the `ShellRewriter` composition paths for all three shell kinds.

## [3.0.6] - 2026-11-23
- Addressed the cmd.exe command-injection security advisory [GHSA-wx65-9pfv-4xx5](https://github.com/alastairlundy/CliInvoke/security/advisories/GHSA-wx65-9pfv-4xx5).
- Tightened argument validation for cmd runner compositions.
- Hardened metacharacter escapes in the cmd composition path.
- Runner identification now matches shell runners by exact file name.

## [3.0.5] - 2026-11-16

### Changed
- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.13 to 10.0.15 (pinned to < 11.0.0).
- Updated Microsoft.Extensions.Hosting and Microsoft.Extensions.DependencyInjection to 10.0.15 (tests and benchmarks).

## [3.0.4] - 2026-10-19

### Fixed

- Fixed an issue where a fast-running process on macOS would throw `Win32Exception` ("No such process") if it exited whilst a `ProcessResourcePolicy` was being applied to it.
- `ProcessConfigurationBuilder` now applies working-set limits only on Windows, macOS, and FreeBSD, and processor affinity only on Windows and Linux, avoiding unsupported calls on other platforms.
- Fixed an XML documentation comment issue in `MiddlewareContext`.

### Changed

- Updated Microsoft.Extensions.Logging.Abstractions and Microsoft.Extensions.Caching.Memory from 10.0.12 to 10.0.13.

## [3.0.3] - 2026-10-02

### Changed

- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.12 to 10.0.13.
- Updated internal Polyfill version from 11.4.0 to 11.4.5.

### Fixed

- `RunnerConfigurationFactory` now inserts a `--` terminator before dash-prefixed targets for non-shell runners (e.g. `sudo`), so option-parsing runners treat the target as the command to run rather than as an option. PowerShell and `cmd.exe` runners are unaffected.

## [3.0.2] - 2026-09-27

### Fixed
- Environment variables, user credentials, and the administrator verb are now applied to the process that actually starts (previously silently discarded in every invocation pattern).
- Fixed macOS and FreeBSD suspend/resume signals: macOS children were stopped and never resumed, and FreeBSD suspend/resume were inverted.
- The default `ProcessResourcePolicy` affinity mask now selects every logical processor instead of pinning multi-core machines to half the cores.
- The invocation pipeline now pipes `ProcessConfiguration.StandardInput` in Raw and Buffered modes, and the one-call bypass path delivers end-of-file so stdin-reading children no longer hang.
- Kill-induced stdin copy faults are absorbed instead of failing the invocation; genuine source-stream errors still propagate.
- `ProcessExitConfiguration.CancellationThrowsException` is now honoured (it was previously a dead setting).
- `MiddlewareItems.TryGet<T>`, `CachingFilePathResolver.TryResolveFilePath`, and static `BufferedProcessResult.Equals(null, null)` no longer throw on invalid input.
- `ProcessExceptionInfo<TProcessResult>.Dispose()` no longer disposes the caller-owned `UserCredential`.
- `ProcessMiddlewareBuilder.Build()` preserves middleware registration order across registration styles.
- `ShellDetector` fixes: the Unix `ps` probe runs through `sh -c` so `$$` expands, Unix version parsing keeps the dots, and Windows `pwsh` detection is invoked non-interactively instead of starting a REPL.
- `DefaultShellMiddleware` no longer recurses infinitely during shell detection.
- `ProcessResult` no longer reports a zero `ExitTime` with a negative duration after a wait.
- Fixed a linked `CancellationTokenSource` leak in the forceful-timeout wait.
- `FromProcessStartInfo` maps `RedirectStandardInput`, treats non-empty `ArgumentList` as canonical over `Arguments`, and no longer reads Windows-only credential properties on Unix.
- The post-exit validation middleware adapter now honors inner-rule null semantics for non-buffered results.
- `GetFirstOutputLine()` splits on `Environment.NewLine` like its siblings.
- `FilePathResolver` now throws `FileNotFoundException` for rooted paths that do not exist.

## [3.0.1] - 2026-09-24

### Changed
- Backported shell command composition and escaping from v3.1 into an internal `ShellRewriter`, with property-based tests covering PowerShell, `cmd.exe`, and POSIX shell metacharacters.
- Updated the root, Core, and Specializations READMEs to use v3 construction and middleware patterns, remove stale API references, and link to the published documentation.
- Updated example projects to use the stable `CliInvoke` 3.0.0 and `CliInvoke.Core` 3.0.0 packages instead of `3.0.0-beta.3`.

### Fixed
- `UsePowerShell()` and `UseCmd()` now use the backported `ShellRewriter` output for the final invocation. Non-empty `ProcessConfiguration.ArgumentList` values are preserved and take precedence over `Arguments`; PowerShell uses discrete arguments, while `cmd.exe` uses its parser-compatible escaped command string.
- Corrected target-path quoting for PowerShell and `cmd.exe` so embedded quotes, expansions, and shell metacharacters remain literal.
- `UseCmd()` now preserves the source configuration's `UseShellExecution` setting.
- `ProcessConfiguration.ArgumentList` now throws `ArgumentNullException` when assigned a list containing `null`. Empty-string entries remain valid.
- `ProcessResult` now throws `ArgumentNullException` when constructed with a null `ExecutedFilePath`.

## [3.0.0] - 2026-09-13

CliInvoke 3.0.0 is the first stable release of the v3 line.

Themes:
- `CliRun` is now a stateless, batteries-included defaults facade.
- The public API of `ExternalProcess`, `ProcessInvoker`, and `ProcessConfigurationBuilder` is tightened and sealed where appropriate.
- `ProcessResult` equality is made symmetric across the result hierarchy.
- Platform-specific process control adapters, output-truncation middleware, retry middleware, caching file-path resolver, and exit validation primitives are now first-class.

> **Migration target for removed APIs:** callers of the removed `CliRun.Use*`
> methods, the removed `ProcessInvoker`/`ExternalProcess` constructors, and the
> `ExitConfiguration` setter should move to `IProcessInvoker` (or resolve one
> from the DI container). A consolidated guide is available in
> [Migrating to 3.0.0](site/docs/migration-guides/3.0.0.md).

### Added
- Output truncation middleware with configurable size limits and custom handlers.
- `CachingFilePathResolver` and DI registration extensions for file-path caching.
- Retry middleware (`UseRetryPolicy`) with configurable policies, linear backoff, and delay clamping.
- `IRetryClassifier` abstraction for custom retry decisions.
- `ValidationRule` primitive for post-exit process validation.
- `RetryBackoffStrategy.Linear` option; retry delay clamped to `Task.Delay` maximum.
- `Canceled` and `Signal` properties on `ProcessResult` for cancellation and signal handling.
- `GetTerminatingSignal` control-adapter heuristic.
- Platform-specific process control adapters (`UnixProcessControlAdapter`, `WindowsProcessControlAdapter`).
- `ProcessValidationException` type.
- `IProcessResultValidator` and `CommonValidationRules` for exit validation.
- `ProcessExitConfiguration` for exit-code and signal validation.
- Localization resources in `CliInvoke` (`Resources.resx` / `Resources.Designer.cs`).
- `maxBufferedOutputBytes` on `CliRun` string-args buffered path for capping buffered output size.
- `DefaultShellMiddleware` that auto-detects the user's default shell and wraps commands in it.
- `UseDefaultShell()` convenience extension method on `IProcessMiddlewareBuilder`.
- `ShellArgumentEscaper.EscapeForPosixShell` for POSIX shell (bash/zsh/fish) escaping.
- `ShellMiddlewareOptions` for configuring shell wrapping behaviour (renamed from `PowerShellMiddlewareOptions`).

### Changed

- **`InvocationContext.Result` / `.Middleware` ownership documented (no API change).**
  These properties are now documented as owned by specific middleware: the only legitimate mutators are the `MiddlewareChain` walker, the terminal delegate that bridges the chain to the pipeline, and any propagating middleware that short-circuits the chain. Caller code must not read or write them outside those mutators. This is a documentation-only change; the setters are retained.
- **`ExitConfiguration` is now read-only.** `IExternalProcess.ExitConfiguration` and `ExternalProcess.ExitConfiguration` are read-only `{ get; }` properties supplied at construction time. The `ExitConfiguration` setter and any `WithExitConfiguration(...)` method do not exist. Construct `ExternalProcess` with the exit configuration via its constructor.
- **`ProcessInvoker` reduced to two constructors.** The partial overloads `(IExternalProcessFactory, MiddlewareItems?)` and `(IExternalProcessFactory, IEnumerable<IProcessMiddleware>)` were removed. The surviving constructors are `(IExternalProcessFactory)` and `(IExternalProcessFactory, IEnumerable<IProcessMiddleware>, MiddlewareItems?)`.
- **`ExternalProcess` is sealed.** The class is now `sealed`; no public or protected extension points remain.
- **`ProcessConfigurationBuilder` is sealed.** The concrete builder is now `sealed`. Fluent chaining via the `IProcessConfigurationBuilder` interface is unaffected.
- **`ProcessResult` equality is symmetric.** `ProcessResult.Equals(object?)` now uses exact runtime-type matching so that `a.Equals(b) == b.Equals(a)` holds across the `ProcessResult` hierarchy. `BufferedProcessResult` and `PipedProcessResult` were audited to satisfy the same symmetry contract. `ProcessResult` is intentionally **not** sealed in this release (sealing is deferred).
- **`null == null` now returns `true` for result, configuration, and exception-info types.** `ProcessResult`, `BufferedProcessResult`, `ProcessConfiguration`, and `ProcessExceptionInfo<TProcessResult>` equality operators now implement standard null-safe semantics: `null == null` is `true`, `null == x` is `false`, and the operators never throw. Previously `null == null` could throw or return `false` depending on the type.
- **`BufferedProcessResult` equality now includes `ProcessId`.** The `Equals` and `GetHashCode` overrides consider `ProcessId`, matching the base `ProcessResult` contract. Two results from the same command but different PIDs now compare unequal. This is a stricter but correct contract.
- **`UserCredential.GetHashCode` excludes `Password`.** The hash is computed from `Domain`, `UserName`, and `LoadUserProfile` only. `Password` still participates in `Equals` content comparison but never in the hash. Distinct passwords with the same user/domain may collide. This is contract-legal and documented. No `SecureString` unwrapping occurs in hash paths.
- **Truncation `0`-cap is now a valid zero-byte cap.** Passing `0` as the `maxStandardOutputBytes` or `maxStandardErrorBytes` cap now produces empty text with the `WasTruncated` flag set. Previously `0` was treated as "no cap" (same as `null`/negative). The three spellings are: `null` = no cap, negative = no cap, `0` = zero-byte cap.
- **Narrowed catch blocks surface previously swallowed failures.** Bare `catch (Exception)` blocks across `ShellDetector`, `ProcessWrapper`, and `ExternalProcess` have been narrowed to catch only their documented expected exceptions. Unexpected exceptions (including `OperationCanceledException` in the PowerShell-to-cmd fallback path) now propagate to the caller.
- **Unix admin/credential requests now throw `PlatformNotSupportedException`.** `UnixProcessControlAdapter.RequireRunningAsAdmin` and `UnixProcessControlAdapter.SetUserCredential` (with a non-null credential) now throw `PlatformNotSupportedException` instead of silently no-oping. This makes the cross-platform contract honest. Callers on Unix who relied on the silent no-op must handle or guard the exception. Windows behaviour is unchanged.
- **`Configuration` is init-only on `IExternalProcess` and `ExternalProcess`.**
- **`TargetFilePath` is init-only** and the `ProcessWrapper` constructor adjusted accordingly.
- **`IFilePathResolver` dropped** from `PowershellProcessConfiguration` constructor, `PowershellProcessInvoker`, and `PowerShellMiddleware`.
- **`ProcessConfigurationFactory` collapsed** to two static spec-callback overloads.
- `CliInvoke.Extensions` folded into the main `CliInvoke` package.
- Dead `InternalsVisibleTo` grants across `Core` and `Specializations` stripped out.
- Solution layout cleaned: `Middleware` folder removed, `Extensions.Tests` wired.
- Process launch and logging paths made more reliable.
- `AddEnumerable` now fails fast on null entries.
- **`ProcessConfiguration.TargetFilePath` is now `required`.** Object initialisers must set this property.
- **`ProcessConfiguration.ArgumentList` rejects null and takes precedence over `Arguments`.** A null list throws `ArgumentNullException`; when both `Arguments` and `ArgumentList` are set, `ArgumentList` wins.
- **`ProcessConfiguration` uses C# 14 `field` keyword** for backing fields, removing manual backing-field declarations.
- DI extensions converted to C# 14 extension blocks.
- `ProcessInvocationPipeline` accesses `ExitConfiguration.MaxBufferedOutputBytes` directly (null-safety fix).
- `BufferedProcessResult.WasTruncated` made immutable and included in equality.
- Shell argument escaping tightened; `ShellArgumentEscaper` relocated to `Specializations`.
- `PathEnvironmentVariable` moved to `CliInvoke`; `FilePathResolverBase` dropped.
- `ArgumentsSpec` internals reworked.
- `UseRetryPolicy` DI registration fixed to decorate the active (last) `IFilePathResolver` registration.
- Default `IProcessResultValidator.ShouldRetry` inverted to `!Validate(result)`.
- Negative `RetryOptions.BaseDelay` and `MaxAttempts` below 1 are now rejected.
- Per-call allocations eliminated in result parsing and argument building.
- LINQ usage removed from `ProcessConfiguration` to cut allocations.
- Extension types relocated into `src/CliInvoke/Extensions` tree.
- `PipedProcessResult` references scrubbed from docs and skills.
- `IFilePathResolver`, `IProcessMiddleware`, and `MiddlewareChain` interfaces updated; `MiddlewareChain` now non-nullable.
- `ConfigureAwait(false)` on every await site in `src`. A package-free CI guard enforces this policy on every build.
- Cancellation-reason race eliminated: `WaitForExitOrForcefulTimeoutAsync` and `CancelWithInterrupt` no longer use `CancellationToken.Register` callbacks.
- `ExternalProcess` lifecycle synchronization: start gate and `_processWrapper` swap serialized under a private lock.
- `ShellDetector` Unix flow uses cancellation checkpoints.
- `ForcefulExit` self-guards on exited processes.
- UTF-8 boundary truncation uses incremental decoding.
- Dead-code removal across `UnixProcessControlAdapter`, `WindowsProcessControlAdapter`, and `ProcessWrapper`.
- Started event null-guard on `ProcessWrapper`.
- `$HOME` stale-index fix in `CachingFilePathResolver.EnumerateDirectories`.
- `CachingFilePathResolver` key normalization per-OS casing rules.
- `OutputTruncationMiddleware` reads truncation cap from exit configuration; `MaxSize` renamed to `MaxBytes`.
- Retry middleware reworked around the classifier.
- `MiddlewareItems` internals reworked for faster lookups.
- Reduced constructor code duplication in `ExternalProcess`.
- Extracted duplicated `CliRun` code into a shared helper.
- `README.md`, `GLOSSARY.md`, and `CONTRIBUTING.md` updated.
- ADR 0001 (IVT-minimization principle) and ADR 0002 (why not CliWrap) added.
- Migration guides for 3.0.0 and v1-to-v2 refreshed.
- Getting-started and architecture documentation refreshed.
- Middleware, configuration, and troubleshooting guides updated.
- Release notes and README updated with all breaking changes and behaviour changes.
- External-process config-seam migration document absorbed into `site/docs/migration-guides/3.0.0.md` §9; standalone file removed.
- Removed stale `3.0.0-beta` / `pre-release` labels from README, AGENTS.md, comparison table, and Specializations README.
- Added missing license notices to example source files.
- Updated stale documentation (benchmarks README, supported OS, building guide, architecture and configuration guides).
- Fixed the getting-started docs: bumped the package version to 3.0.0 and corrected a non-compiling `WorkingDirectoryPath` example.
- Fixed the `ProcessInvoker` constructor signature in the middleware docs.
- Fixed stale v1 API references across documentation and READMEs.
- Rewrote agent skill descriptions for consistency.
- Removed decision-ledger citations from documentation and tests, and from `GLOSSARY.md`.
- Added the 3.0.0 breaking-changes changelog and migration guide.
- Fixed a code sample in Section 6 of the migration guide.
- Added a migration guide for the `ExternalProcess` no-mutation contract.
- Made agent skills consistent for the 3.0 targeting note and reconciled the credential API.
- Added agent skills targeting the 3.0 API (with evaluation task sets).
- Modernized the `WCountLib.Providers.wc` example for CliInvoke v3 (relicensed to MIT).
- `Microsoft.Extensions.Caching.Memory` 10.0.11 added to `Directory.Packages.props` for the new `CachingFilePathResolver`.
- Bumped `github/codeql-action/upload-sarif` from 4.37.7 to 4.37.8 in the Scorecard workflow.

### Removed
- **`CliRun` static mutable state removed.** `CliRun.UseExternalProcessFactory` and `CliRun.UseFilePathResolver` no longer exist. `CliRun` retains only its `Run*`/`FireAndForget` methods, and each call now allocates a fresh `ProcessInvocationPipeline` (with a fresh `ExternalProcessFactory` and default `FilePathResolver`) per call. There is no process-wide configurable state to leak between calls. Callers needing a custom factory or resolver must use `IProcessInvoker` (or DI) instead of `CliRun`. No `[Obsolete]` shim or bridge method was added (direct cutover).
- **`ExternalProcess` keeps only constructor C.** Constructors `(IFilePathResolver, string)` and `(ProcessConfiguration, ProcessExitConfiguration?)` were removed. `ExternalProcess` is now constructed with `(IFilePathResolver, ProcessConfiguration, ProcessExitConfiguration?)`.
- **`BuilderProcessConfiguration` bridge subclass deleted.**
- **`PipedProcessResult` and the `Piped` invocation path removed.**
- **`CmdProcessInvoker` and `PowershellProcessInvoker` wrappers deleted.**
- **`FilePathResolverBase` class removed.**
- **`InvocationMode` enum removed.**
- **`IDisposable` dropped from `ProcessConfiguration`.**

### Fixed
- Fixed `ProcessResult` equality asymmetry and audited the result subclasses (`BufferedProcessResult`).
- Fixed an issue with the `BufferedProcessResult.Equals` method.
- Fixed `ExternalProcess` to resolve the file path at `Start`/`StartAsync` without mutating the provided `Configuration`.
- Fixed `ExternalProcess.StartAsync(config, ct)` to dispose the old wrapper and reattach event handlers.
- Fixed code smells: null safety, an inverted condition, null equality, a dead override, and dictionary equality.
- Sorted environment variables by key in `GetHashCode` for ordering independence.
- `ShellInformation.GetHashCode` now hashes the target file path case-insensitively, matching its `Equals` comparison. Instances whose paths differ only in letter casing are equal and no longer land in different hash buckets when used as dictionary or set keys.
- Fixed the expected path in the `Resolve_CrossPlatform_PathEnv_Executable` test.
- `Canceled` no longer reports `false` after graceful timeout cancellation.
- Fixed the `AllowExceptionsIfUnexpected` cancellation window to measure actual exit skew: the expected exit time is now captured when the wait begins instead of being re-derived inside the exception handlers. Timeout cancellations that resolve on time are swallowed, and genuine failures that resolve more than 1 second from the expected exit time are re-thrown. Previously the difference was computed against a re-derived expected exit time, so it matched the configured timeout threshold and exceptions were re-thrown for any timeout longer than 1 second.
- Deadlock resolved: buffered/piped capture now starts without awaiting process exit.
- `LocateFileFromDirectory` rechecks resolved `FileInfo` existence before returning.
- POSIX argument escaping fixed: `EscapeInner` double-backslashes before quotes and emits POSIX backslashes literally for correct round-tripping.
- Stale escaping expectations in `ProcessConfigurationBuilderTests` corrected.
- Argument-escaping assertions now platform-aware.
- `ProcessValidationException` constructors fixed.
- `UserCredential` constructor and validation rules fixed.
- Retry delay overflow is caught and clamped to `Task.Delay` maximum.
- `RetryMiddleware` XML docs now honestly state that retries apply to classifier-approved results and that pipeline exceptions propagate without retry.
- `FromProcessStartInfo` XML docs document the per-stream redirect-flag collapse via OR into the single `OutputRedirection` flag.
- Validator registration methods use `Add{Lifetime}` after `RemoveAll` with XML docs stating the single-threaded registration convention.
- `FilePathResolver` Unix filename match now compares `f.Name` (extracted via `Path.GetFileName`) on both platforms with documented inferred-directory semantics for relative subpaths.
- A race in `ExternalProcess` where the start gate and wrapper swap could interleave is fixed (both serialized under a private lock).
- Fixed flaky resource policy application on fast-exiting processes.
- Fixed validator registration extensions to use `Add` instead of `TryAdd` so re-registration works.
- Fixed `CachingFilePathResolver` cache keys to respect per-OS path casing rules.
- Fixed a Unix `FilePathResolver` filename match issue.
- Fixed `PathEnvironmentVariable` to expand `~` and `C:\Users` paths in a single pass.
- Fixed stale `PowerShellMiddlewareOptions` references in docs, tests, and middleware guide (renamed to `ShellMiddlewareOptions`).
- Fixed null-unsafe equality operators on primitives.
- Fixed a duplicate in `GetHashCode` in `ProcessExitConfiguration`.

## [2.11.8] - 2026-11-23
- Addressed the cmd.exe command-injection security advisory [GHSA-wx65-9pfv-4xx5](https://github.com/alastairlundy/CliInvoke/security/advisories/GHSA-wx65-9pfv-4xx5).
- Tightened argument validation for cmd runner compositions.
- Hardened metacharacter escapes in the cmd composition path.
- Runner identification now matches shell runners by exact file name.

## [2.11.7] - 2026-11-10

### Changed
- Updated DotExtensions from 10.6.2 to 10.6.3.
- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.14 to 10.0.15 (pinned to < 11.0.0).
- Updated Microsoft.Extensions.Hosting and Microsoft.Extensions.DependencyInjection to 10.0.15 (tests and benchmarks).

## [2.11.6] - 2026-11-03

### Changed
- Updated DotExtensions from 10.6.1 to 10.6.2.
- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.13 to 10.0.14.
- Updated Microsoft.Extensions.Hosting and Microsoft.Extensions.DependencyInjection to 10.0.14 (tests and benchmarks).

## [2.11.5] - 2026-10-14
This release addresses the argument-injection security advisory [GHSA-h4rx-7jm8-fr3g](https://github.com/alastairlundy/CliInvoke/security/advisories/GHSA-h4rx-7jm8-fr3g)

### Changed
- Updated Microsoft.Extensions.DependencyInjection.Abstractions to 10.0.13.
- Updated internal Polyfill version to 11.4.5.

### Fixed
- `RunnerProcessFactory` now inserts a `--` terminator before dash-prefixed targets for non-shell runners (e.g. `sudo`), so option-parsing runners treat the target as the command to run rather than as an option. PowerShell runners are unaffected.
- `ShellDetector` no longer strips version separators before `GracefulParse`, fixing version parsing for shells that report versions like `5.9` (previously parsed as `59.0`).
- `ArgumentsBuilder.AddEnumerable(string)` restores join-then-escape behavior: raw values are joined first, then escaped once at the final `Add` call, matching the `IFormattable` overload. The joined value is also validated against the argument validation logic before appending.

## [2.11.4] - 2026-09-28

### Fixed
- **Stdin redirection override** – `StartAsync` was forcing `RedirectStandardInput = true` even when the configuration didn't ask for it; it now honours the `RedirectStandardInput` flag.
- **Negative `RuntimeDuration`** – `ExternalProcess` was reading a not-yet-set `ExitTime` when the `Exited` event raced the `HasExited` poll, producing bogus negative durations; it now reads the OS exit time directly with a `UtcNow` fallback.
- **Credential disposal** – `ProcessExceptionInfo.Dispose()` was disposing a caller-owned `Credential` shared with the originating configuration, leaving it unusable afterward.
- **Unix suspend/resume** – `SIGCONT` was hardcoded to Linux's signal 18, so macOS never resumed; FreeBSD's suspend/resume were inverted. Now uses BSD layout (17/19) on macOS/Catalyst/FreeBSD and Linux layout (18/19) elsewhere.
- **Shell detection hangs** – Windows probes (`pwsh --version`, `cmd /c ver`) launched interactive sessions that blocked until timeout; they now exit immediately.

## [2.11.3.1] - 2026-09-20
### Fixed
* Fixed packaging issues with 2.11.3

## [2.11.3] - 2026-09-20

### Changed
* Pinned CliInvoke.Core dependency version to version range between 2.11.3 and less than 3.0.0
* Pinned DotExtensions dependency version to version range between 10.5.2 and less than 11.0.0
* Pinned CliInvoke dependency version to version range between 2.11.3 and less than 3.0.0
* Updated internal Polyfill version from 11.3.0 to 11.4.0
* Updated DotExtensions version from 10.5.1 to 10.5.2

## [2.11.2] - 2026-09-13

### Deprecated
- Deprecated `IProcessConfigurationFactory` methods for removal in v3
- Deprecated `ProcessPipeHandler.Shared` for removal in v3
- Deprecated `ProcessConfigurationFactory` methods for removal in v3
- Deprecated `PowershellProcessInvoker` methods for removal in v3
- Deprecated `CmdProcessInvoker` methods for removal in v3
- Deprecated several extension methods for removal in v3

### Fixed
- Fixed a race condition in EOF pipe reads. Running the same process concurrently could throw `OperationCanceledException`.

### Changed
- Updated internal Polyfill from 11.2.0 to 11.3.0
- Updated to use CliInvoke.Core 2.11.2 and CliInvoke 2.11.2

## [2.11.1] - 2026-09-10

### Fixed
- Fixed an equality comparison bug in the `ProcessConfiguration` `Equals` method
- Fixed equality operators so that they handle null comparisons correctly
- Fixed `ShellDetector` shell version parsing for non bash based shells
- Fixed potentially inaccurate shell detection in `ShellDetector` on Unix based operating systems
- Fixed internal `ProcessWrapper` class throwing the wrong exception in some cases such as Access being denied or file not being found
- Fixed `ExternalProcess` not catching expected exceptions on pipe reads after process exits
- Fixed potential issues of pipe reads hanging in `ExternalProcess`
- Fixed null-safety in ProcessExceptionInfo.Equals for its `UserCredential` object named `Credential`.
- Cleaned up `PowershellProcessConfiguration` executable lookup

### Changed
- Updated to use CliInvoke.Core 2.10.6 and CliInvoke 2.10.6
- Updated `Microsoft.Extensions.DependencyInjection.Abstractions` from 10.0.11 to 10.0.12

## [2.11.0] - 2026-09-02

### Changed
- Improved `FilePathResolver` path resolution performance
- Improved `ShellDetector` detection performance
- Updated to use CliInvoke.Core 2.11.0 and CliInvoke 2.11.0

### Deprecated
- Deprecated `PipedProcessResult` ahead of removal in v3
- Deprecated some extensions for removal in v3
- Deprecated `PowershellProcessInvoker` and `CmdProcessInvoker` ahead of removal in v3

## [2.10.8] - 2026-10-14

### Changed
- Updated Microsoft.Extensions.DependencyInjection.Abstractions to 10.0.13.
- Updated internal Polyfill version to 11.4.5.

### Fixed
- `RunnerProcessFactory` now inserts a `--` terminator before dash-prefixed targets for non-shell runners (e.g. `sudo`), so option-parsing runners treat the target as the command to run rather than as an option. PowerShell runners are unaffected.
- `ShellDetector` no longer strips version separators before `GracefulParse`, fixing version parsing for shells that report versions like `5.9` (previously parsed as `59.0`).
- `ArgumentsBuilder.AddEnumerable(string)` restores join-then-escape behavior: raw values are joined first, then escaped once at the final `Add` call, matching the `IFormattable` overload. The joined value is also validated against the argument validation logic before appending.

## [2.10.7] - 2026-09-13

### Deprecated
- Backported `PipedProcessResult` deprecation warnings from the 2.11.x line

### Fixed
- Fixed the same EOF pipe read race condition as 2.11.2
- Fixed a deprecation warning in extensions

### Changed
- Updated to use CliInvoke.Core 2.10.7, CliInvoke 2.10.7, and CliInvoke.Specializations 2.10.7

## [2.10.6] - 2026-09-10

### Fixed
- Fixed an equality comparison bug in the `ProcessConfiguration` `Equals` method
- Fixed equality operators so that they handle null comparisons correctly
- Fixed `ShellDetector` shell version parsing for non bash based shells
- Fixed potentially inaccurate shell detection in `ShellDetector` on Unix based operating systems
- Fixed internal `ProcessWrapper` class throwing the wrong exception in some cases such as Access being denied or file not being found
- Fixed `ExternalProcess` not catching expected exceptions on pipe reads after process exits
- Fixed potential issues of pipe reads hanging in `ExternalProcess`
- Fixed null-safety in ProcessExceptionInfo.Equals for its `UserCredential` object named `Credential`.
- Cleaned up `PowershellProcessConfiguration` executable lookup

### Changed
- Updated to use CliInvoke.Core 2.10.6 and CliInvoke 2.10.6
- Updated `Microsoft.Extensions.DependencyInjection.Abstractions` from 10.0.11 to 10.0.12

## [2.10.5] - 2026-08-30

### Fixed
- Fixed shell metacharacter escaping in RunnerProcessFactory. Added tests covering the new escaping behavior.

### Changed
- Updated to use CliInvoke.Core 2.10.5 and CliInvoke 2.10.5

## [2.10.4] - 2026-08-26

### Changed
- Updated to use CliInvoke.Core 2.10.4 and CliInvoke 2.10.4
- Improved security when running processes created using `RunnerProcessFactory`
- Improved security when running processes via Specialization powered configurations and invokers.

## [2.10.3] - 2026-08-19

### Fixed
- Fixed `ProcessConfiguration.Equals` to correctly compare `RequiresAdministrator` and `WindowCreation` properties instead of comparing `ResourcePolicy` twice, and added both properties to `GetHashCode` for consistency
- Fixed `RunnerProcessFactory.CreateRunnerConfiguration` to chain `RequireAdministratorPrivileges()` on the existing builder instead of replacing it with a fresh one, preserving all accumulated configuration when admin privileges are required

### Changed
- Updated to use CliInvoke.Core 2.10.3 and CliInvoke 2.10.3

## [2.10.2] - 2026-08-15

### Fixed
- Corrected the upper bound validation for processor affinity.
- Centralized the processor affinity upper bound and made the related tests processor-count-aware.
- Replaced `nint`/`IntPtr.MaxValue` with a netstandard2.0-compatible computation in the processor affinity policy.

### Changed
- Updated Polyfill version from 11.0.1 to 11.2.0
- Updated DotExtensions from 10.5.0 to 10.5.1
- Updated to use CliInvoke.Core 2.10.2 and CliInvoke 2.10.2

## [2.10.1] - 2026-08-05

### Fixed
- Fixed potential race conditions in `ProcessWrapper`'s `Start` method for fast exiting processes.
- Fixed an issue where `WaitForExitAsync` waiting for End Of File would block indefinitely on piped outputs

### Changed
- Updated to use CliInvoke 2.10.1

## [2.10.0] - 2026-07-31

### Added
- Added a constructor overload that accepts `IEnumerable<string>` in `ProcessConfiguration`.

### Changed
- Reduced code duplication in `ProcessConfiguration` constructors.
- Improved formatting in `ProcessConfiguration`.
- Updated DotExtensions from 10.4.0 to 10.5.0.

## [2.9.4] - 2026-08-30

### Security
- Security re-backport of 2.10.5 ArgumentList fix (CWE-78, CWE-88). The 2.9.3 escaping-based backport was proven still vulnerable: a double quote in caller arguments could break OS-level quoting and let the wrapped shell reassemble a second command.

### Changed
- RunnerProcessFactory composes the wrapped command as a list of separate argument tokens, and ToStartInfoExtensions delivers them through `ProcessStartInfo.ArgumentList` on .NET 8+ so the OS quotes each value independently and no caller value can alter how the wrapped command is split.
- Add `PolyUseEmbeddedAttribute=true` in CliInvoke.Specializations so each project's polyfill copy stays private (prevents CS0433/CS0121).
- Guard `[OverloadResolutionPriority(2)]` on the obsolete `FromStartInfo` with `#if NET9_0_OR_GREATER` in CliInvoke.Extensions.

### Fixed
- Port three admin-flag preservation regression tests from 2.10.5.

## [2.9.3] - 2026-08-30

### Fixed
- Fixed shell metacharacter escaping in RunnerProcessFactory. Added tests covering the new escaping behavior.

### Changed
- Updated to use CliInvoke.Core 2.9.3 and CliInvoke 2.9.3

## [2.9.2] - 2026-08-19

### Fixed
- Fixed `ProcessConfiguration.Equals` to correctly compare `RequiresAdministrator` and `WindowCreation` properties instead of comparing `ResourcePolicy` twice, and added both properties to `GetHashCode` for consistency
- Fixed `RunnerProcessFactory.CreateRunnerConfiguration` to chain `RequireAdministratorPrivileges()` on the existing builder instead of replacing it with a fresh one, preserving all accumulated configuration when admin privileges are required

### Changed
- Updated to use CliInvoke.Core 2.9.2 and CliInvoke 2.9.2

## [2.9.1] - 2026-08-15

### Fixed
- Corrected the upper bound validation for processor affinity.
- Centralized the processor affinity upper bound and made the related tests processor-count-aware.
- Replaced `nint`/`IntPtr.MaxValue` with a netstandard2.0-compatible computation in the processor affinity policy.

### Changed
- Updated Polyfill version from 11.0.1 to 11.0.2
- Updated DotExtensions from 10.4.0 to 10.5.1
- Updated to use CliInvoke.Core 2.9.1 and CliInvoke 2.9.1

## [2.9.0] - 2026-07-19

### Changed
- Updated Polyfill from 10.11.2 to 11.0.1
- Updated DotExtensions from 10.3.3 to 10.4.0
- Scaled the graceful-cancellation wait with the configured timeout, replacing the fixed 30-second `GracefulTimeoutWaitSeconds` constant with `CalculateGracefulTimeoutWaitSeconds(timeout)` (returns `min(10 + floor(timeout * 0.05), 20)`). A 10s timeout now waits 10s (was 30s); a 200s timeout is capped at 20s. The `GracefulCancel_InterruptSignals_Success` test bound is now derived from the same formula (wait + 5s, capped at 60s) so it stays in sync if the formula changes again.
- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.9 to 10.0.10
- Fixed British English spelling in XML doc comment for AddCustomResultValidatorsExtensions ("customize" → "customise")

### Deprecated
- Deprecated FilePathResolver.Shared static property (marked [Obsolete] ahead of removal in v3)

## [2.8.5] - 2026-08-30

### Changed
- Replace `ArgumentCompositionHelper`-based command composition with direct `ArgumentTokenizer` usage so the wrapped command is built from discrete tokens and `ProcessStartInfo` delivers them through `ArgumentList`.
- Rename `ArgumentParser` to `ArgumentTokenizer` (matches 2.10.x naming).
- `RunnerProcessFactory` now tokenises runner args, the target path, and the caller's arguments separately, letting the OS quote each value independently when it composes the final command line.
- `ProcessConfiguration`'s first constructor initialises `ArgumentsList`; `Equals` covers `RequiresAdministrator` and `WindowCreation`.

### Removed
- Remove `ArgumentCompositionHelper` and its pre-quoting helpers.

## [2.8.4] - 2026-08-30

### Fixed
- Fixed shell metacharacter escaping in RunnerProcessFactory.

### Changed
- Updated to use CliInvoke.Core 2.8.4 and CliInvoke 2.8.4

## [2.8.3] - 2026-06-30

### Fixed
- Fixed `ProcessTimeoutPolicy.Default` so it uses the parameterless constructor (3 minutes) rather than being hardcoded to 30 minutes, aligning the static `Default` value with the documented default-constructor behavior.
- Fixed `ProcessResourcePolicy` constructor throwing an exception if ProcessorAffinity was set to 1 or less (minimum supported value is 1 (0x0001))
- Fixed an issue where the `ProcessResourcePolicy` constructor would not throw an Exception if ProcessorAffinity was set to a number greater than the 2x the `Environment.ProcessorCount` property
- Changed `UserCredential.LoadUserProfile` to default to `null` instead of `false`, so that the builder-produced `UserCredential` matches the configuration's actual default

### Changed
- Updated `.gitignore` to exclude `/waza-results` and `skills-lock.json`.
- Bumped `Polyfill` from `10.8.1` to `10.11.2`.
- Updated to use CliInvoke.Core 2.8.3 and CliInvoke 2.8.3

## [2.8.2] - 2026-06-12

### Changed
- Updated `.gitignore` to include agent skills and Lunet build artifacts.
- Updated `Polyfill` from 10.7.0 to 10.8.1.
- Updated `DotExtensions` from 10.3.2 to 10.3.3.
- Updated `Microsoft.Extensions.DependencyInjection.Abstractions` from 10.0.8 to 10.0.9.

## [2.8.1] - 2026-05-31

### Fixed
- Fixed an issue where timeout threshold wasn't reduced to 3 minutes
- Fixed a Dependency Injection ambiguous constructor issue in `ProcessInvoker`
- Fixed an issue with `ExternalProcess` where `WaitForBufferedExitOrTimeout` would cause an exception to be thrown
- Fixed Dependency Injection registration issues with `ProcessInvoker`
- Fixed a Dependency Injection ambiguous constructor issue in `ProcessInvoker`

### Changed
- Updated to use CliInvoke.Core 2.8.1 and CliInvoke 2.8.1

## [2.8.0] - 2026-05-31

### Added
- Added `WaitForPipedExitOrTimeoutAsync` to `IExternalProcess`
- Added `WaitForPipedExitOrTimeoutAsync` to `ExternalProcess`

### Changed
- Reduced timeout threshold to 3 minutes
- Refactored `ProcessInvoker` class to internally use `IExternalProcessFactory` and `IExternalProcess` to reduce code duplication
- Updated to use CliInvoke.Core 2.8.0 and CliInvoke 2.8.0

## [2.7.1] - 2026-05-31

### Changed
- Update internal Polyfill version from 10.5.1 to 10.7.0
- Reduced private helper method code usage in `ProcessInvoker`
- Updated to use CliInvoke.Core 2.7.1 and CliInvoke 2.7.1

## [2.7.0] - 2026-05-16

### Added
- Added a simpler overload to `ProcessConfiguration`
- Added a simpler overload to `ProcessExitConfiguration`.
- Ported `CliRun` facade to `CliInvoke` 2.7. CliRun is a new beginner-friendly entry point providing static RunAsync / Run*Async methods for simple process invocation without boilerplate (zero DI setup required, but allows optional DI injection of some services)

### Changed
- Backported README improvements and PATTERNS.md from v3.
- Updated test dependencies.
- Updated `.gitignore`.
- Reduced timeout threshold to 10 minutes. A future minor version may reduce this further.
- Improve ProcessConfiguration `ToString` method performance
- Updated `ProcessWrapper` for improved handling.
- Addressed potential Resource Policy setting race condition.
- Updated to use CliInvoke.Core 2.7.0 and CliInvoke 2.7.0
- Minor xml doc comment tweaks

## [2.6.0] - 2026-04-26

### Added
- Added a new ProcessConfiguration constructor. This is intended to replace the original constructor

### Changed
- Reduced compiler warnings and disabled obsolete warnings
- Updated DotExtensions to version 10.3.0
- Switched to using DotExtensions' PATH Environment variable resolving code from DotPrimitives and removed dependency on DotPrimitives
- Added a static `Shared` instance to `FilePathResolver`
- General formatting improvements and spelling corrections
- Updated to use CliInvoke.Core 2.6.0 and CliInvoke 2.6.0
- Added a test for `PowershellProcessInvoker`

### Deprecated
- Deprecated `IProcessConfigurationFactory`. This will be removed in CliInvoke v3
- Deprecated the original ProcessConfiguration constructor. This will be removed in CliInvoke v3
- Deprecated `ProcessConfigurationFactory`. This is replaced by a static Factory class in CliInvoke v3

### Fixed
- Fixed an issue with `PowershellProcessInvoker` that would cause it to throw an ArgumentException upon instantiation. This will be backported to 2.5.x

## [2.5.4] - 2026-04-26

### Changed
- Updated internal Polyfill version from 10.1.1 to 10.3.0
- Updated DotExtensions version from 10.2.0 to 10.2.3
- Updated Microsoft.Extensions.DependencyInjection.Abstractions version from 10.0.5 to 10.0.7
- Updated to use CliInvoke.Core 2.5.4 and CliInvoke 2.5.4

## [2.5.3] - 2026-04-12

### Changed
- Updated internal Polyfill version from 9.23.0 to 10.1.1
- Removed deprecation of `IFilePathResolver` interface. The `ResolveFilePath` method signature in the interface is deprecated and will be replaced with a new method signature in CliInvoke v3
- Updated DotPrimitives version from 4.3.3 to 4.4.0
- Updated DotExtensions version from 10.1.1 to 10.2.0
- README fixes
- Removed deprecation of `FilePathResolver` class. The `ResolveFilePath` method signature in the class is deprecated and will be replaced with a new method signature in CliInvoke v3
- Updated to use CliInvoke.Core 2.5.3 and CliInvoke 2.5.3

## [2.5.2] - 2026-04-02

### Changed
- Updated internal Polyfill version from 9.22.0 to 9.23.0
- Updated DotExtensions version from 10.0.0 to 10.1.1
- Updated to use CliInvoke.Core 2.5.2 and CliInvoke 2.5.2

### Deprecated
- Deprecated `IProcessPipeHandler` for removal in CliInvoke v3
- Deprecated `RunnerProcessInvokerBase` for removal in CliInvoke v3
- Deprecated `DefaultRunnerProcessInvoker` for removal in CliInvoke v3
- Deprecated `ProcessPipeHandler` for removal in CliInvoke v3
- Deprecated `AddDerivedRunnerProcessInvoker` and  `AddDefaultRunnerProcessInvoker` methods for removal in CliInvoke v3

### Fixed
- Fixed a potential issue where Graceful cancellation on Windows would not free an allocated console leading to leaking memory
- Fixed possible cancellation related race conditions
- Fixed an issue where the wrong exception type was attempted to be caught in cancellation methods

## [2.5.1] - 2026-03-21

### Changed
- Updated AOT Compatibility property in `CliInvoke.Core.csproj` to only be set to true on .NET 8+
- Reduced warnings regarding supported and unsupported OSes in `IProcessResourcePolicyBuilder`
- Updated AOT Compatibility property in `CliInvoke.csproj` to only be set to true on .NET 8+
- Reduced warnings regarding supported and unsupported OSes in `ProcessResourcePolicyBuilder`
- Updated to use CliInvoke.Core 2.5.1 and CliInvoke 2.5.1
- Updated AOT Compatibility property in `CliInvoke.Extensions.csproj` to only be set to true on .NET 8+
- Updated AOT Compatibility property in `CliInvoke.Specializations.csproj` to only be set to true on .NET 8+

### Fixed
- Fixed a potential issue where CliInvoke Graceful cancellation on Unix and Windows may not have been Trimming safe or AOT compatible despite CliInvoke advertising itself as Trimming safe and AOT compatible. It is now fixed to be Trimming safe and AOT compatible on .NET 8+. This fix is also backported to CliInvoke 2.4 via version 2.4.4

## [2.5.0] - 2026-03-18

### Added
- Added `IExternalProcessFactory`, an interface for easily creating `IExternalProcess` instances.
- Added `ExternalProcessFactory`, the implementation of `IExternalProcessFactory` for easily creating `IExternalProcess` instances.
- Added support for `IExternalProcessFactory` and `ExternalProcessFactory`

### Changed
- Updated DotExtensions version from 9.7.4 to 10.0.0
- Updated DotPrimitives version from 4.3.2 to 4.3.3
- Updated to use CliInvoke.Core 2.5.0 and CliInvoke 2.5.0

### Deprecated
- Deprecated `IProcessConfigurationBuilder`'s `SetStandardOutputPipe` and `SetStandardErrorPipe` methods for removal in CliInvoke.Core v3
- Deprecated `ProcessConfigurationBuilder`'s `SetStandardOutputPipe` and `SetStandardErrorPipe` methods for removal in CliInvoke v3
- Deprecated `ProcessConfiguration`'s `FromStartInfo` static extension method as deprecated for removal in CliInvoke v3. This is being replaced with a replacement method called `FromProcessStartInfo`

### Fixed
- Fixed an issue where ProcessPipeHandler didn't make use of the CancellationToken passed to its methods (Backported to 2.4.3)

## [2.4.5] - 2026-04-02

### Changed
- Updated internal Polyfill version from 9.22.0 to 9.23.0
- Updated DotExtensions version from 9.7.4 to 9.7.5
- Updated to use CliInvoke.Core 2.4.5 and CliInvoke 2.4.5

### Fixed
- Fixed a potential issue where Graceful cancellation on Windows would not free an allocated console leading to leaking memory
- Fixed possible cancellation related race conditions
- Fixed an issue where the wrong exception type was attempted to be caught in cancellation methods

## [2.4.4] - 2026-03-21

### Changed
- Updated AOT Compatibility property in `CliInvoke.Core.csproj` to only be set to true on .NET 8+
- Updated AOT Compatibility property in `CliInvoke.csproj` to only be set to true on .NET 8+
- Updated to use CliInvoke.Core 2.4.4 and CliInvoke 2.4.4
- Updated AOT Compatibility property in `CliInvoke.Extensions.csproj` to only be set to true on .NET 8+
- Updated AOT Compatibility property in `CliInvoke.Specializations.csproj` to only be set to true on .NET 8+

### Fixed
- Fixed a potential issue where CliInvoke Graceful cancellation on Unix and Windows may not have been Trimming safe or AOT compatible despite CliInvoke advertising itself as Trimming safe and AOT compatible. It is now fixed to be Trimming safe and AOT compatible on .NET 8+

## [2.4.3] - 2026-03-18

### Changed
- Updated internal Polyfill version from 9.20.0 to 9.22.0
- Updated to use CliInvoke.Core 2.4.3 and CliInvoke 2.4.3
- Added FreeBSD as a supported OS attribute for `PowershellProcessInvoker`

### Fixed
- Fixed an issue where `ProcessPipeHandler` didn't make use of the CancellationToken passed to its methods
- Removed nuisance OS Support warnings for `ProcessPipeHandler`

## [2.4.2] - 2026-03-14

### Changed
- Updated internal Polyfill version from 9.18.0 to 9.20.0
- Updated to use CliInvoke.Core 2.4.2 and CliInvoke 2.4.2

### Fixed
- Fixed an issue where `RunnerProcessFactory` failed to adequately apply runner configuration arguments and runner process arguments to a runner process.
- Fixed an issue where `ProcessInvoker`'s `ExecuteAsync` method would attempt Standard Input Redirection without checking first if it was requested
- Fixed an issue with `CmdProcessConfiguration` that would cause an Argument exception to be thrown if instantiated due to an empty or whitespace string parameter value in the constructor
- Fixed an issue with `CmdProcessConfiguration` that caused cmd to stay open after being executed

## [2.4.1] - 2026-03-12

### Changed
- Switched to using Central Package Management
- Updated internal Polyfill version from 9.12.0 to 9.18.0
- Updated DotExtensions version from 9.7.0 to 9.7.3
- Updated `Microsoft.Extensions.DependencyInjection.Abstractions` version from 10.0.3 to 10.0.4
- Updated to use CliInvoke.Core 2.4.1 and CliInvoke 2.4.1

## [2.4.0] - 2026-02-24

### Added
- Added `IShellDetector` interface for detecting default system Shell
- Added `IExternalProcess` (the interface for `ExternalProcess`). This is not an injectable service and exists to enable a possible future `ExternalProcess` Factory pattern, and/or allow alternate implementations.
- Added `ShellDetector` implementation of `IShellDetector` for detecting default system Shell
- Added `ExternalProcess`. An alternative to the Process Invocation design pattern. This version makes use of CliInvoke v2's file path resolver and process pipe handling as well as internal CliInvoke helper code.
- Added registration of `IShellDetector` and `ShellDetector` in `AddCliInvoke` method

### Changed
- Updated to use CliInvoke.Core 2.4.0

## [2.3.4] - 2026-02-24

### Changed
- Updated internal Polyfill version from 9.9.0 to 9.10.0
- Updated DotExtensions version from 9.6.2 to 9.7.0
- Updated to use CliInvoke.Core 2.3.4 and CliInvoke 2.3.4

## [2.3.3] - 2026-02-15

### Changed
- Updated internal Polyfill version from 9.8.1 to 9.9.0
- Updated DotPrimitives version from 4.3.1 to 4.3.2
- Updated DotExtensions version from 9.6.1 to 9.6.2
- Updated to use CliInvoke.Core 2.3.3 and CliInvoke 2.3.3

## [2.3.2] - 2026-02-14

### Changed
- Updated DotExtensions version from 9.5.1 to 9.6.1
- Backported readme improvements
- Updated to use Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.2 to 10.0.3
- Updated to use CliInvoke.Core 2.3.2 and CliInvoke 2.3.2

### Fixed
- Fixed xml doc comment grammar issues

## [2.3.1] - 2026-02-04

### Changed
- Refactor `WaitForExitNoTimeoutAsync` to use `WaitForExitOrGracefulTimeoutAsync` with fallback to forceful.
- Extract `GracefulInterruptCancellation` method in `GracefulCancellation`.

## [2.3.0] - 2026-01-23

### Added
- Added CancellationToken support to `IProcessPipeHandler`
- Added `IProcessResultValidator<TProcessResult>` This is the replacement for `ProcessResultValidation`.
- Added `CommonValidationRules` static class for common Validation Rules
- Added Graceful Cancellation via Signals on Windows and Unix
- Added `ProcessResultValidator<TProcessResult>` implementation
- Added CancellationToken support to `ProcessPipeHandler`
- Added DI registration of `IProcessResultValidator<ProcessResult>`, `IProcessResultValidator<BufferedProcessResult>`, and `IProcessResultValidator<PipedProcessResult>` in `AddCliInvoke` method
- Added `AddValidationRules<TProcessResult>Func<TProcessResult, bool>[] validationRules, ServiceLifetime serviceLifetime = ServiceLifetime.Scoped)` DI registration method
- Added `AddCustomResultValidators<TProcessResult, TProcessResultValidator>(TProcessResultValidator validator, ServiceLifetime serviceLifetime = ServiceLifetime.Scoped)` DI registration method

### Changed
- Replaced manual `ArgumentOutOfRangeException` instantiation and throwing with cleaner Throw method calls
- Updated `ProcessExceptionInfo` class
- Updated `ProcessConfigurationFactory` to use default `ArgumentsBuilder` validation
- Updated `ArgumentsBuilder` logic to allow setting empty arguments
- Removed unnecessary Process `HasStarted` internal helper method. `ProcessWrapper`'s `HasStarted` property is used instead
- Reduced code duplication in `ProcessInvoker` implementation class
- Updated to use CliInvoke.Core 2.3.0 and CliInvoke 2.3.0

### Deprecated
- Deprecated `ProcessConfiguration`'s `StandardOutput` and `StandardError` properties. These will be removed in CliInvoke.Core v3
- Deprecated `ProcessResultValidation` enum. This will be replaced with a new Result Validation system in CliInvoke.Core v3
- Deprecated `ResultValidation` property in `ProcessExitConfiguration`. This will be replaced in CliInvoke.Core v3
- Deprecated `ProcessResult`'s `WasSuccessful` property
- Deprecated `IFilePathResolver` interface. This will be removed in version 3. CliInvoke uses File Path Resolving as an implementation detail and CliInvoke main package will migrate to use an alternative file path resolving interface

### Fixed
- Fixed xml doc comment issues

## [2.2.1] - 2026-01-21

### Changed
- Updated internal Polyfill version from 9.6.0 to 9.7.4
- Updated DotPrimitives version from 4.1.0 to 4.2.0
- Updated DotExtensions version from 9.3.1 to 9.4.1
- Updated Microsoft.Extensions.DependencyInjection.Abstractions from 10.0.1 to 10.0.2
- Updated to use CliInvoke.Core 2.2.1 and CliInvoke 2.2.1

### Fixed
- Fixed an issue where an empty StandardOutput in `BufferedProcessResult` constructor would throw an ArgumentException
- Fixed an issue with `ProcessInvoker` exit code validation logic if exit code validation fails

## [2.2.0] - 2025-12-29

### Added
- Add `ProcessExceptionInfo` type for detailed process failure information.
- Add initial `Configuration.FromStartInfo` extension method.
- Add File Path Resolve unit tests.
- Add XML doc comments across the codebase.
- Add initial reworked string escape code.

### Changed
- Rework `FilePathResolver` to use DotExtensions and DotPrimitives.
- Rework Powershell Unix detection to resolve file path and remove reliance on `which`.
- Improve file path resolver performance.
- Compute target file path once in Process Configuration.
- Deprecate Classic Powershell Configuration.
- Switch to DotExtensions package.
- Switch to DotPrimitives 4.1.0.
- Clean up Argument Exceptions.
- Polyfill Argument Exceptions.
- Remove unnecessary new instantiation.

### Fixed
- Fix Cancellation Token ignored in Timeout methods.
- Fix potential issue with Process wrongly reporting starting.
- Fix standard input issue.
- Fix issues with File Path Resolver.
- Fix duplicate argument escaping.
- Fix typos in exception strings.
- Fix copyright header issue.
- Fix incorrect license notice.
- Fix issues with old package id and namespaces.

### Removed
- Remove remote process running detection and process disposal detection.
- Remove no longer needed localized phrase.

## [2.1.5] - 2026-01-02

### Changed
- Update to use CliInvoke main package 2.1.5

### Fixed
- Fixed an issue where Cancellation Token is ignored in some circumstances
- Fixed an issue where `ProcessWrapper` could attempt to apply a Resource Policy to a Process even if the Process hasn't started successfully
- Fixed an issue where `ProcessInvoker`'s `ExecutePipedAsync` method would attempt to redirect Standard Input before the process has started

## [2.1.4] - 2025-12-26

### Changed
- Update internal Polyfill version from 9.3.4 to 9.5.0
- Update to CliInvoke 2.1.4
- Replaced outdated package Ids and namespaces in readmes and some file headers.

### Fixed
- Fixed an issue with Standard Input incorrectly being applied to `ProcessWrapper` (CliInvoke's internal Process wrapper class) in `ProcessInvoker`

## [2.1.3] - 2025-12-18

### Changed
- Update to use CliInvoke main package 2.1.3

### Fixed
- Fixed a bug where FilePathResolver's implementation of Path Environment Variable Resolving would lead to incorrect file path evaluation due to an incorrect if statement evaluation.

## [2.1.2] - 2025-12-11

### Changed
- Updated to Polyfill version 9.3.4 from 9.1.0
- Updated to Microsoft.Extensions.DependencyInjection.Abstractions version 10.0.1 from 10.0.0

## [2.1.1] - 2025-11-18

### Changed
- Added Trimming test project
- Added AOT test project
- Update to internal Polyfill version 9.1.0 from 9.0.3

### Fixed
- Fixed an issue that caused Trimming warning IL2091 when used in a Trimmed Application
- Fixed nullability inconsistency issues

## [2.1.0] - 2025-11-14

### Added
- Added .NET 10  TFM and switched to C# language version 14
- Added Trimming Support and AOT support
- Added `UseCustomFilePathResolver<TResolver>` extension member method to register custom File Path Resolver implementations. This uses C# 14's extension members system and thus requires C# 14

### Changed
- Renamed namespaces to start with `CliInvoke` instead of `AlastairLundy.CliInvoke`
- Updated `IUserCredentialBuilder` to not accept null strings
- Updated internal Polyfill version from 8.9.1 to 9.0.3
- Improved `FilePathResolver` resolving logic
- Updated `UserCredentialBuilder` to not accept null strings
- Add .NET Standard 2.0 fallback for null checks using Polyfill's `Ensure` static methods
- Removed dependency on DotExtensions
- Updated to use CliInvoke Core 2.1.0
- Updated `Microsoft.Extensions.DependencyInjection.Abstractions` from 9.0.10 to 10.0.0

## [2.0.1] - 2025-11-18

### Changed
- Update internal Polyfill version from 8.9.1 to 9.1.0
- Updated DotExtensions from 8.6.3 to 9.0.0
- Update Core and Main to 2.0.1
- Update Microsoft.Extensions.DependencyInjection.Abstractions from 9.0.10 to 9.0.11

## [2.0.0] - 2025-10-28

### Added
- Added `IProcessConfigurationFactory`
- Added abstract class `RunnerProcessInvokerBase` that inherits from `IProcessInvoker`
- Added `IRunnerProcessFactory`. An interface for creating Processes that run other processes.
- Added support for Graceful Cancellation after specified Timeout
- Added support for Forceful Cancellation after specified Timeout
- Added `ProcessCancellationExceptionBehaviour` enum to enable configuring Cancellation Exception behaviour (i.e. suppressing the exception, allowing it, or allowing the exception if unexpected). This has been added as a property to `ProcessExitConfiguration`, with updates to the class to support the addition.
- Added `DefaultProcessRunnerInvoker`. The default implementation of RunnerProcessInvokerBase
- Added `RunnerProcessCreator`. A class implementation of `IRunnerProcessCreator` for creating Processes that run other processes.
- Added `IProcessConfigurationFactory` and `ProcessConfigurationFactory` dependency injection setup to the `AddCliInvoke` extension method
- Added convenience extension methods that make CliInvoke more ergonomic to use.

### Changed
- Updated `ProcessResult` to implement `IEquatable<ProcessResult>`
- Updated `PipedProcessResult` to implement `IDisposable` and dispose of the Stream parameters when Dispose or DisposeAsync is called
- Changed default value for `ProcessResourcePolicy`'s `PriorityBoostEnabled` value from true to false
- Updated `EnvironmentVariablesBuilder` to allow enabling/disabling exceptions if duplicate keys are attempted to be added.
- Updated `IProcessInvoker` to allow specifying ProcessConfiguration disposal after invoker use
- Updated Specialization `ProcessConfiguration` derived classes to work with the updated `ProcessConfiguration` class
- Improved robustness of `ProcessTimeoutPolicy` parameter checks during creation
- Clarified OS support for `IProcessResourcePolicyBuilder` methods
- Annotated `IProcessInvoker` methods to indicate lack of support for IOS and tvOS
- Reworked `ProcessInvoker` implementation to not require `IProcessFactory`
- Moved `ProcessConfiguration`'s `ToProcessStartInfo` method logic to `ApplyProcessConfiguration` internal extension method in `CliInvoke`
- Moved extension methods to `CliInvoke` main package
- Moved `ProcessTimeoutPolicy` and `ProcessResultValidation` properties from `ProcessConfiguration` into a new type `ProcessExitConfiguration`
- Moved Builder implementations from `CliInvoke` to `CliInvoke.Core`
- Moved `FilePathResolver` into CliInvoke.Core directly
- Moved `IFilePathResolver` into CliInvoke.Core directly
- Renamed `IEnvironmentVariablesBuilder` methods to avoid ambiguous method usage
- Renamed `EnvironmentVariablesBuilder` methods to avoid ambiguous method usage
- Restructured `IProcessInvoker` interface with methods for `ExecuteAsync`, `ExecuteBufferedAsync`, and `ExecutePipedAsync`

### Removed
- Removed `CliCommandConfiguration`. This has been replaced by `ProcessConfiguration`
- Removed `ICliCommandConfigurationBuilder` and `CliCommandConfigurationBuilder`. These have been replaced by `IProcessConfigurationBuilder` and `ProcessConfigurationBuilder` respectively
- Removed `ICliCommandInvoker` and `CliCommandInvoker` This has been replaced with `IProcessInvoker`
- Removed `StartInfo` property from `ProcessConfiguration`
- Removed Primitives subnamespace
- Removed `TryApplyUserCredential` extension method
- Removed redundant constructor in `ProcessConfiguration`
- Removed `UserCredential` `IsSupportedOnCurrentOs` extension method
- Removed `IProcessFactory`
- Removed `IProcessTimeoutPolicyBuilder` and `ProcessTimeoutPolicyBuilder`. These builders added hardly any benefit for the complexity they added
- Removed `ProcessFactory`
