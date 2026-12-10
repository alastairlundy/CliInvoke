---
title: Troubleshooting
layout: simple
---

# Troubleshooting

Use this guide to identify the root cause of a CliInvoke failure by category
rather than by surface symptom. Each section names the failure mode, lists
the most common causes observed in this codebase, and gives a concrete
detection method.

## How to use this page

1. Identify which category matches the symptom (process hangs, exception on
   shutdown, exit code mismatch, file not found, garbled output, etc.).
2. Walk the **Common causes** list top-to-bottom; each cause is a single,
   specific mistake with a fix.
3. Use the **Detection** subsection to confirm the cause with a tool
   before changing code.

---

## Resource Management

CliInvoke exposes exactly four [Resource-Owning Types](guides-resource-disposal.md#terminology)
that hold unmanaged handles or sensitive memory: `IExternalProcess`,
`UserCredential`, `UserCredentialSpec`, and `ProcessConfigurationBuilder`
(owning its `UserCredentialSpec`; any `Credential` and `StandardInput`
you supply to the builder remain yours to dispose). Every reported
leak in this library traces back to one of these four.

### Symptoms

- `System.IO.IOException: Too many open files` (Linux/macOS) or
  `ERROR_HANDLE_DISK_FULL` / `0x80070005` Access Denied (Windows).
- `ObjectDisposedException` on `StandardOutput`, `StandardError`, or
  `StandardInput`.
- Heap grows monotonically; `SecureString` content is still present in
  process memory after the configuration is logically done.
- Child processes outlive the parent (zombie processes on Unix).

### Common causes

1. **A factory-created `IExternalProcess` is not disposed.** The only
   `IExternalProcess` you receive is one you create via
   `IExternalProcessFactory.CreateExternalProcess`. You own that
   lifetime. Wrap it in `using` or call `Dispose()` in a `finally`
   block. (`StartAsync` returns `Task`, not a process; an
   `IExternalProcess` created by the invoker's pipeline is created and
   disposed by that pipeline, so the invoker path cannot leak one.)
2. **Disposing a `StandardInput` stream too early.** The `StreamWriter` you assign to
   `ProcessConfiguration.StandardInput` is **caller-owned**. `ProcessConfiguration` does not dispose
   it. Do not dispose it while the process is still reading from it; dispose it only after the
   invocation completes. The redirected output streams the process owns are released when the
   `IExternalProcess` is disposed. The interface exposes no live `StandardOutput` /
   `StandardError` properties; captured output lives on the result.
3. **A `UserCredential`, a standalone `UserCredentialSpec`, or a builder-owned `UserCredentialSpec` is not disposed.**
   All three hold a `SecureString`. A standalone `UserCredential` or a `UserCredentialSpec` you create
   and own must be wrapped in `using` (the spec and the `UserCredential` it builds have independent
   lifetimes). A `UserCredentialSpec` configured through `ProcessConfigurationBuilder.ConfigureUserCredential`
   is owned and disposed by the builder, so do not dispose it yourself. A `UserCredential` assigned to
   `ProcessConfiguration.Credential` is **not** disposed by the configuration. Dispose it yourself.
4. **Reusing a `ProcessConfiguration` is allowed.** `ProcessConfiguration` is not disposable, so it can
   be safely reused across invocations. Ensure any `StandardInput` stream or `UserCredential` you supplied
   is not disposed until after the final invocation that references it.
5. **Capturing a `ProcessConfiguration` into a closure** that extends
   beyond the invocation, leaking the `SecureString` until the closure
   is collected.

### Detection

| Platform | Command | What to look for |
|----------|---------|------------------|
| Any | `dotnet-counters monitor --process-id <pid> --counters System.Runtime` | Rising `gc-handle-count` or `allocated-bytes` with no plateau. |
| Any | `dotnet-counters monitor --process-id <pid> --counters Microsoft.AspNetCore.Hosting` (if hosted) | Open file handles via the `file-descriptors` counter on .NET 8+. |
| Linux | `ls /proc/<pid>/fd \| wc -l` and `ls -l /proc/<pid>/fd` | Handle count grows across invocations; pipes to defunct children. |
| macOS | `lsof -p <pid> \| wc -l` | Same as Linux, including Unix domain sockets to children. |
| Windows | Process Explorer → View → Lower Pane View → Handles | `Pipe` handles with no matching `Process` close; `File` handles to `cmd.exe` / `pwsh.exe`. |
| Windows | `Get-Process -Id <pid> \| Select-Object Handles, NonpagedSystemMemorySize64` | `Handles` rising; nonzero `ChildCount` after parent exit. |
| Any | `dotnet-gcdump collect -p <pid>` then `dotnet-gcdump analyze <file>` | Retained graph contains `SecureString` or `StreamWriter` after disposal should have run. |

For the canonical disposal contracts, see
[Resource Disposal](guides-resource-disposal.md).

---

## OS-Specifics

CliInvoke selects control adapters, shells, and path-matching behavior
based on `OperatingSystem.IsWindows()` /
`OperatingSystem.IsLinux()` / `OperatingSystem.IsMacOS()`. Code that
worked on one OS may fail on another when the developer assumed a
specific platform behavior.

### Symptoms

- `FileNotFoundException` for an executable that exists on disk.
- `Win32Exception` on Linux for a process-control call.
- Process exits immediately with no error output.
- Process refuses to terminate on cancellation; or terminates, but child
  processes remain.

### Common causes

1. **Case-sensitive path or executable name on Linux/macOS.**
   `FilePathResolver` uses `MatchCasing.CaseSensitive` on Unix; passing
   `/usr/local/bin/MyTool` will not resolve to `/usr/local/bin/mytool`.
   Verify exact case with `which <name>` (Unix) or `where.exe <name>`
   (Windows).
2. **Windows-only shells invoked on Unix.** `cmd`, `cmd.exe`, and
   Windows PowerShell's `powershell.exe` are not present on Unix. Use
   the `CliInvoke.Specializations` shell middleware instead.
   `UsePowerShell()` wraps the command for `pwsh` (PowerShell Core),
   which runs on Windows, macOS, Mac Catalyst, Linux, and FreeBSD,
   while `UseCmd()` targets `cmd.exe` and is Windows-only. Note that
   the PowerShell team's own support for FreeBSD is
   unofficial; CliInvoke does not require any PowerShell-side
   guarantees beyond `pwsh` being installed and runnable on the
   target host. For other Unix shells, supply the shell executable
   explicitly.
3. **macOS and BSD-family signal differences.** `SIGSTOP` is signal 17 on macOS and
   FreeBSD but 19 on Linux, and `SIGCONT` is 19 on macOS and FreeBSD but 18 on Linux.
   `UnixProcessControlAdapter` accounts for both; do not hardcode signal numbers in
   caller code.
4. **Process-group vs. process-only termination.** On Unix, killing the
   parent PID does not signal its children. Use
   `ProcessExitBehaviour.ForcefulExit` to attempt to terminate child
   processes together with the parent. It does not guarantee that every
   descendant is killed. The tree-kill is best-effort. Descendants
   spawned while the tree is being killed may survive. CliInvoke does
   not add a post-kill delay or a second kill pass, matching
   .NET's own `Kill(entireProcessTree: true)` semantics.
5. **Domain credential passed on Linux.** `UserCredential.Domain` and
   `LoadUserProfile` are Windows-only concepts. On Unix the active
   adapter is `UnixProcessControlAdapter` (not
   `WindowsProcessControlAdapter`), and its `SetUserCredential` throws
   `PlatformNotSupportedException` when any credential field is
   populated. The value is rejected outright, not silently lost. An
   all-null credential such as the default `UserCredential.Null` is a
   no-op.
6. **Path-separator assumptions.** Backslash-separated paths fail on
   Unix. Use `Path.Combine` or pass arguments as separate `string[]`
   entries rather than concatenating with `\`.
7. **Windows "graceful" timeout degrades to forceful termination.** With
   `ProcessExitBehaviour.GracefulExit`, the interrupt is best-effort on
   Windows. Delivering the interrupt requires attaching to the child
   process's console (`AttachConsole(child)`), which typically fails when
   the caller itself is running in a console window. When the attach
   fails, no signal is sent (no `CTRL_BREAK_EVENT`/`CTRL_C_EVENT`
   reaches the child), and the child is force-terminated after the
   grace period. The observable symptom is a timed-out child killed
   with `ExitCode != 0` and no chance to run cleanup handlers, with no
   signal-related error surfaced. On Unix the same configuration sends
   SIGTERM and is genuinely graceful. If clean shutdown on Windows is
   required, prefer an application-level shutdown mechanism (a flag
   file, named pipe, or command the child polls/accepts) over relying
   on console control events.

### Detection

| Platform | Command | What to look for |
|----------|---------|------------------|
| Any | `RuntimeInformation.IsOSPlatform(OSPlatform.Linux)` in a scratch app | Confirms runtime detection matches expectation. |
| Linux | `which <executable>` | Missing executable; non-zero exit indicates the name is not on `PATH`. |
| Linux | `test -x <path> && echo executable` | Confirms the execute bit is set. |
| Windows | `where.exe <executable>` | PATH resolution matches the executable passed to `ProcessConfiguration`. |
| Linux | `ps -o stat= -p <pid>` | Single-character state code; `Z` = zombie, `T` = stopped, `R` = running. No header to parse. |
| macOS | `ps -o stat= -p <pid>` | Same as Linux. |
| Linux / macOS | `pgrep -P <ppid> -o stat=` | Lists child PIDs of `<ppid>` and their state codes; identifies orphaned children. |

Supported platforms and their status are listed in
[Supported Operating Systems](Supported-OperatingSystems.md). iOS, tvOS,
and Browser targets are not supported because `System.Diagnostics.Process`
is unavailable on those platforms.

---

## Async & Threading

CliInvoke is async-first. Most threading failures in caller code come
from misusing `CancellationToken`, mixing sync and async disposal, or
blocking on a task in a way that deadlocks under a captured
`SynchronizationContext`.

### Symptoms

- `OperationCanceledException` thrown even though cancellation was not
  requested.
- Process appears to hang at shutdown; the application does not exit.
- `TaskCanceledException` wrapping a `TimeoutException` at an unexpected
  point.
- Deadlock in a UI app (WinForms / WPF / MAUI) or ASP.NET (pre-Core)
  when the code blocks on `.Result` / `.Wait()`.
- `AggregateException` containing `ObjectDisposedException` after
  `await using` completes.

### Common causes

1. **Not passing `CancellationToken` to invoker methods.** Without a
   token, cancellation has no effect; the invoker ignores
   `ProcessExitConfiguration.RequestedCancellationExitBehaviour` until
   the process exits on its own.
2. **Confusing timeout cancellation with user cancellation.** A
   `ProcessTimeoutPolicy` that elapses triggers cancellation. If
   `cancellationThrowsException: true` is set, callers must catch
   `OperationCanceledException` regardless of whether the user or the
   timer caused it.
3. **Assuming `IExternalProcess` is async-disposable.** It implements
   `IDisposable` only. No type in CliInvoke implements
   `IAsyncDisposable`, so there is no `DisposeAsync` for `await using`
   to prefer. Dispose it once, synchronously, with `using` or a
   `finally` after the result is captured (see the Resource Disposal
   guide).
4. **Blocking on `.Result` or `.Wait()` under a captured context.**
   WinForms, WPF, and legacy ASP.NET install a single-threaded
   `SynchronizationContext`. The default `await` resumes on that
   context, which is blocked. Fix with `.ConfigureAwait(false)` in
   library code, or refactor the UI handler to `await` end-to-end.
5. **Capturing `CancellationToken.None` into a long-lived field.** A
   token captured at startup cannot be cancelled. Either accept the
   token as a parameter or build a `CancellationTokenSource` whose
   lifetime matches the operation.
6. **Cancellation after `IExternalProcess.Dispose()`.** Cancelling after
   the process is disposed raises `ObjectDisposedException`. Register
   the cancellation callback via `CancellationToken.Register` and check
   `IsCancellationRequested` before touching the process.

### Detection

| Tool | Command | What to look for |
|------|---------|------------------|
| `dotnet-trace` (cross-platform via EventPipe) | `dotnet-trace collect -p <pid> --providers Microsoft-DotNETCore:0x14C14FCC80` (Task / ThreadPool keywords) | ThreadPool starvation; tasks queued but never scheduled. Works on Windows, Linux, and macOS. |
| `dotnet-counters` | `dotnet-counters monitor -p <pid> --counters System.Threading` | `threadpool-thread-count` pinned at the minimum, `queue-length` rising. |
| `dotnet-dump` | `dotnet-dump collect -p <pid>` then `clrthreads` | Threads in `(GC)` or `(debugger)` for long periods; deadlock suspected if all worker threads are blocked on the same Monitor. |
| ETW (Windows only) | `dotnet-trace collect -p <pid> --providers Microsoft-Windows-DotNETRuntime:0x14C14FCC80:Verbose` | Task wait chains showing circular wait. The `Microsoft-Windows-DotNETRuntime` provider is ETW and exists only on Windows; use the EventPipe row above on Linux and macOS. |
| Code review | `rg -n '\.Result\b\|\.Wait()\b\|\.GetAwaiter\(\)\.GetResult\(\)' src/` (ripgrep is not preinstalled; install it separately, or use your editor's "Find in Files" on the same pattern) | Any of these inside library code (under `src/CliInvoke*`) is a defect. Library code must be awaitable end-to-end. |

If the failure involves the process itself, see
[Resource Management](#resource-management) for disposal-related
deadlocks.

---

## Configuration & Timeouts

These failures are not bugs in caller threading or disposal. They are
configurations of `ProcessExitConfiguration`, `ProcessTimeoutPolicy`,
and `ProcessExitBehaviour` that produce surprising exit behavior.

### Symptoms

- Process never exits despite the configured timeout elapsing.
- Process is killed before it can write a partial result.
- `TimeoutException` thrown for a process that completed in time.

### Common causes

1. **`ProcessTimeoutPolicy.None` used by accident.** `None` is a
   zero-second, disabled policy. Use
   `ProcessTimeoutPolicy.FromTimeSpan(...)` or
   `ProcessTimeoutPolicy.Default` (2 minutes, the same value the
   parameterless `ProcessTimeoutPolicy()` constructor returns, with
   cancellation enabled).
2. **`ProcessExitBehaviour.WaitForExit` with cancellation.** When the
   behaviour is `WaitForExit`, the process is not signalled on
   cancellation; the caller must terminate the process manually.
3. **`ProcessExitConfiguration.CreateGraceful` paired with a very short
   timeout.** Graceful exit sends `SIGTERM`/`Ctrl+C` and waits. If the
   timeout is shorter than the application's cleanup time, the
   configuration forces a forceful exit and the buffered output is
   truncated.
4. **Timeout that is shorter than process startup.** Long-starting
   executables (e.g. JVM-based tools) trip the timeout before producing
   any output, producing a misleading "process hung" diagnosis.

Note: invokers return one of two result types, `ProcessResult`
and `BufferedProcessResult`. Neither represents an exit *policy*; the
policy is always on `ProcessExitConfiguration` and is consulted before
the result is constructed.

### Detection

- Log the resolved `ProcessExitConfiguration` at the start of each
  invocation: `ILogger.LogDebug("Exit config: {Timeout}, {Behaviour}",
  policy.TimeoutThreshold, policy.TimeoutExitBehaviour)`.
- Reproduce locally with a longer timeout and `ProcessExitBehaviour.ForcefulExit`
  to distinguish "process is slow" from "process is hung".

---

## Child Output Encoding (Mojibake)

CliInvoke decodes redirected child output as UTF-8
(`Encoding.Default` on .NET 10). Modern tools emit UTF-8, so this default
is right most of the time. Older Windows tools emit text in the console's
OEM code page (CP437, CP850) or an ANSI code page (CP1252). Decoding those
bytes as UTF-8 produces [mojibake](https://en.wikipedia.org/wiki/Mojibake),
the same bytes read with the wrong character table.

### Symptoms

- Replacement characters (`U+FFFD`, �) in captured output.
- Accented or non-English text that renders correctly in a console window
  but arrives doubled or scrambled in `BufferedProcessResult`
  (`Ã©` where the child printed `é`).
- stdout decoded correctly while stderr is garbled, or the reverse.
- `ArgumentException` from `Encoding.GetEncoding(<code page>)` before any
  process starts.

### Common causes

1. **A legacy Windows child emitting OEM or ANSI code-page text.**
   cmd.exe built-ins, .NET Framework-era tools, and anything writing to
   the console with the active code page. The captured bytes are correct;
   UTF-8 is the wrong decoding table for them.
2. **Assuming `Encoding.Default` is the ANSI code page.** It was on .NET
   Framework. On .NET 10 it is UTF-8.
3. **Skipping `CodePagesEncodingProvider` registration.** Code-page
   encodings such as CP850 and CP1252 are not built into the runtime.
   Without
   `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)`,
   `Encoding.GetEncoding(850)` throws `ArgumentException` instead of
   returning the encoding.
4. **Fixing only one stream.** stdout, stderr, and stdin each carry their
   own encoding. Setting `StandardOutputEncoding` alone leaves stderr
   decoding as UTF-8.
5. **Writing stdin in a different encoding than the child reads.** CliInvoke
   copies bytes from the `BaseStream` of the `StreamWriter` you assign to
   `StandardInput`, starting at its current position. The writer's `Encoding`
   applies only when you write text through that writer and call `Flush()`
   before invoking. Rewind the underlying stream afterwards so the copy starts
   at the first byte. Keep the written bytes aligned with
   `StandardInputEncoding` and with what the child expects. See
   [Stdin Piping](./stdin-piping.md) for the copy and close behaviour.

### Fix

Set the encodings explicitly to the child's actual code page. Both APIs
do the same thing:

```csharp
using System.Text;

// Register once at startup; without it, GetEncoding(850) throws.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Encoding oem = Encoding.GetEncoding(850); // confirm the number with `chcp`, below

// Init-property construction (the convenience constructor already redirects output)
ProcessConfiguration config = new ProcessConfiguration(targetFilePath: "legacy-tool.exe")
{
    StandardOutputEncoding = oem,
    StandardErrorEncoding = oem,
};

// Builder construction (all three streams in one call)
ProcessConfigurationBuilder builder = new("legacy-tool.exe");
builder.SetEncoding(standardOutputEncoding: oem, standardErrorEncoding: oem);
```

For redirected stdin, wrap the payload in a `StreamWriter` built with the
same encoding so the bytes you write match what the child decodes.

### Detection

| Platform | Command | What to look for |
|----------|---------|------------------|
| Windows | `chcp` in cmd, or `[Console]::OutputEncoding` in pwsh | The active console code page (437, 850, 1252, 936, ...). Match it in `SetEncoding`. |
| Any | Inspect captured output for `U+FFFD` (�) | The decoder hit bytes invalid in the current encoding. That is the mojibake signature. |
| Any | `Format-Hex` (pwsh) or `xxd` on a redirected sample | Compare the raw bytes against the code page's table to confirm what the child emits. |

The UTF-8 default is deliberate. Any default breaks some class of
children, and UTF-8 is what pwsh 7, git, and node emit, so the fix is an
explicit override rather than a different default. For the history of the
.NET encoding default, see
[Everything wrong with Process in C#](everything-wrong-with-process-in-csharp.md).

---

## Diagnostics Tooling Reference

> The tools listed here are suggestions for further investigation. CliInvoke
> does not endorse, maintain, or warrant any of these third-party tools. Verify
> each tool's current version, license, and security posture before installing.
>
> Commands throughout this guide reference the diagnostic tooling shown below.
> Review any command before running it in your terminal emulator.

| Tool | Install | Purpose |
|------|---------|---------|
| `dotnet-counters` | `dotnet tool install -g dotnet-counters` | Real-time runtime metrics: handles, threads, allocations. Cross-platform. |
| `dotnet-trace` | `dotnet tool install -g dotnet-trace` | `EventPipe`-based traces for performance and deadlock analysis. Cross-platform (Windows, Linux, macOS). |
| `dotnet-dump` | `dotnet tool install -g dotnet-dump` | Memory dump collection and `clrthreads`, `dumpheap`, `gcroot` commands. Cross-platform. |
| `dotnet-gcdump` | `dotnet tool install -g dotnet-gcdump` | Heap snapshot to identify retained objects and `SecureString` leaks. Cross-platform. |
| `dotnet-symbol` | `dotnet tool install -g dotnet-symbol` | Symbol resolution for the above tools' output. Cross-platform. |
| ETW (Windows only) | Built into Windows; `xperf` from Windows SDK | Native Event Tracing for Windows. Use only on Windows. Prefer `dotnet-trace` (EventPipe) for portability. |
| Process Explorer (Windows) | `https://learn.microsoft.com/sysinternals/downloads/process-explorer` | Windows handle and DLL inspection. |
| `lsof` | Preinstalled on macOS; `apt install lsof` on Linux | Per-process file / handle listing. Not installed by default on most Linux distributions. |
| `pgrep` / `pkill` | `procps` package on Linux; preinstalled on macOS | POSIX process lookup; safer than parsing `ps` output. |

For environment-level process inspection on Linux, `/proc/<pid>/{fd,status,task}`
is always available without extra tooling.
