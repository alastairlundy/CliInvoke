# CliInvoke

<!-- Badges -->
[![Latest NuGet](https://img.shields.io/nuget/v/CliInvoke?style=flat-square&label=Latest%20Stable%20Release)](https://www.nuget.org/packages/CliInvoke/)
[![Latest Pre-release NuGet](https://img.shields.io/nuget/vpre/CliInvoke?style=flat-square&label=Latest%20Pre-Release)](https://www.nuget.org/packages/CliInvoke/)
[![Downloads](https://img.shields.io/nuget/dt/CliInvoke?style=flat-square)](https://www.nuget.org/packages/CliInvoke/)
[![GitHub License](https://img.shields.io/github/license/alastairlundy/CliInvoke?style=flat-square)](https://github.com/alastairlundy/CliInvoke/blob/main/LICENSE.txt)
![OpenSSF Scorecard Score](https://img.shields.io/ossf-scorecard/github.com/alastairlundy/CliInvoke?style=flat-square&label=OpenSSF%20Scorecard%20Score)
[![OpenSSF Best Practices](https://www.bestpractices.dev/projects/15411/badge)](https://www.bestpractices.dev/projects/15411)

<img src="https://github.com/alastairlundy/CliInvoke/blob/main/.assets/icon.png" width="192" height="192" alt="CliInvoke Logo">

CliInvoke runs external processes from C# without the `System.Diagnostics.Process` footguns.

* Capture standard output and error in buffered mode without the classic stream deadlocks.
* Enforce timeouts and cancellation, with the process killed when a timeout fires.
* Unit-test your process-calling code by mocking `IProcessInvoker` from `CliInvoke.Core` instead of spawning real processes.

## Table of Contents

* [Features](#features)
* [Comparison vs Alternatives](#comparison-vs-alternatives)
* [Installing CliInvoke](#installing-cliinvoke)
    * [Supported Platforms](#supported-platforms)
* [Examples](#examples)
* [Middleware](#middleware)
* [Resource Disposal](#resource-disposal)
* [Documentation](#documentation)
* [Contributing to CliInvoke](#how-to-contribute-to-cliinvoke)
* [License](#license)
* [Acknowledgements](#acknowledgements)

## Features

* Launch guardrails: the Windows command-line length check catches the ~32,767 character `CreateProcess` limit before the process starts, instead of failing later with Win32 error 206.
* On .NET 11, `ProcessConfiguration.NullStandardHandles` connects a child's standard input, output, and error to the null device. Stdin-reading children get immediate end of file, and no child holds the launcher's pipes. The `CliRun.FireAndForget` and `CliRun.RunAsync` string-argument overloads accept the option by name.
* Mockable design: reference `CliInvoke.Core` abstractions in your libraries and mock `IProcessInvoker` in unit tests.
* A middleware pipeline for logging, retries, output truncation, and post-exit validation; PowerShell and CMD specializations via `UsePowerShell` and `UseCmd` <sup>1</sup>
* Dependency Injection extensions register `IProcessInvoker`, `IExternalProcessFactory`, and middleware from a single `AddCliInvoke()` call.
* Supports AOT compilation and trimming, few dependencies, and [SourceLink](https://learn.microsoft.com/en-us/dotnet/standard/library-guidance/sourcelink) support. Supports .NET 10 and .NET 11.

<sup>1</sup> Specializations library distributed separately.

## Comparison vs Alternatives

CliInvoke is compared against [CliWrap](https://github.com/Tyrrrz/CliWrap/), [ProcessX](https://github.com/Cysharp/ProcessX), and the built-in .NET `Process` class across features like configuration separation, DI support, middleware, cross-platform support, and licensing.

See the [full comparison table](https://alastairlundy.github.io/CliInvoke/docs/comparison) for a detailed feature-by-feature breakdown.

Choose CliInvoke when DI integration, middleware, and mockable abstractions matter. If CliWrap's streaming API fits your project and you don't need those, it remains a solid choice.

## Installing CliInvoke

CliInvoke is available on [the NuGet Gallery](https://nuget.org) but can also be installed via the ``dotnet`` SDK CLI.

The package(s) to install depends on your use case:

* For use in a .NET library – Install the abstractions package. Your developer users can install the Implementation and
  Dependency Injection packages.
* For use in a .NET app – Install the implementation package. It includes DI registration and convenience helpers built in.

| Project type / Need                                                          | Packages to install (dotnet add package ...)                                      | Notes                                                                        |
|------------------------------------------------------------------------------|-----------------------------------------------------------------------------------|------------------------------------------------------------------------------|
| Library author (provide abstractions only)                                   | `CliInvoke.Core`                                                                  | Only the Core (abstractions) package. Consumers can choose implementations. |
| Library or app that needs concrete builders / implementations                | `CliInvoke.Core`, `CliInvoke`                                                     | Implementation package plus Core for models/abstractions.                    |
| Desktop or Console application (common case, use DI & convenience helpers)  | `CliInvoke.Core`, `CliInvoke`                                                     | Includes DI registration and convenience helpers; some Middleware implementations are built into the main package.         |
| Any project that needs platform‑specific or shell specializations (optional) | `CliInvoke.Specializations` (install in addition to the packages above as needed) | Adds Cmd/PowerShell and other specializations; include only when required.   |

### Links to packages

[CliInvoke.Core Nuget](https://nuget.org/packages/CliInvoke.Core)
[CliInvoke Nuget](https://nuget.org/packages/CliInvoke)
[CliInvoke.Specializations Nuget](https://nuget.org/packages/CliInvoke.Specializations)

## Supported Platforms

CliInvoke supports Windows, macOS, Linux, FreeBSD, and Android (untested). Note: the PowerShell middleware does not support Android. Shell specializations via `UsePowerShell` are unavailable there.

CliInvoke targets .NET 10 and .NET 11 only, by design. .NET 8 and .NET 9 leave Microsoft support in November 2026, and supporting netstandard2.0 in v2 added real maintenance cost. The 2.x release line, which supports older runtimes, is itself unsupported after December 1, 2026.

For more details see the [list of supported platforms](https://alastairlundy.github.io/CliInvoke/docs/Supported-OperatingSystems)

## Design Patterns & When to Use Them

CliInvoke provides three core design patterns for invoking processes (with DI + Middleware and the
platform Specializations as composition paths). See [DESIGN_PATTERNS.md](DESIGN_PATTERNS.md) for comprehensive
documentation on each pattern, including a [Which pattern should I use?](DESIGN_PATTERNS.md#which-invocation-pattern-should-i-use)
decision tree and a [Configuration Patterns](DESIGN_PATTERNS.md#configuration-patterns) guide.

* **`CliRun`**, recommended default. Beginner-friendly entrypoint for basic scripting, CI/CD tasks, or simple command execution. Zero boilerplate, optional arguments with sensible defaults. Start here if you are new to CliInvoke.
* **`IProcessInvoker`**, DI-centric pattern for end-to-end process management. Use when building applications that need testability, dependency injection integration, or custom process configuration per invocation.
* **`IExternalProcess` & `IExternalProcessFactory`**, process-like API with DI support. Use when you need granular lifecycle control, manual start/stop sequences, or power-user scenarios similar to `System.Diagnostics.Process`.

> **New to CliInvoke? Start with `CliRun`**. It is the recommended default entry point. Reach for `IProcessInvoker` when you need DI or middleware, and `IExternalProcess` when you need process-level control.

## Examples

### Beginner Friendly / Quickstart

For simple use cases, the `CliRun` helper provides a straightforward API to execute commands with minimal boilerplate:

```csharp
using CliInvoke;
using CliInvoke.Core;

// Execute a command and get the result
ProcessResult result = await CliRun.RunAsync("dotnet", "--version");
Console.WriteLine($"Exit Code: {result.ExitCode}");
```

For capturing output, use `RunBufferedAsync`:

```csharp
using CliInvoke;
using CliInvoke.Core;

// Execute and capture stdout/stderr
BufferedProcessResult result = await CliRun.RunBufferedAsync("dotnet", "--info");
Console.WriteLine(result.StandardOutput);
Console.WriteLine(result.StandardError);
```

`CliRun` is ideal for scripting, quick prototypes, and basic command execution where you don't need dependency injection or advanced configuration.

For detailed documentation on all available patterns and when to use them, see [DESIGN_PATTERNS.md](DESIGN_PATTERNS.md).

### Advanced Configuration

For fine-grained control over process execution, such as custom timeouts, cancellation strategies, buffered vs. non-buffered output, and builder-based configuration, see the **[Configuration Guide](https://alastairlundy.github.io/CliInvoke/docs/guides/configuration)** and the **[Choosing your Invocation Pattern](site/docs/guides/choosing-invocation-pattern.md)** guide in the documentation portal.

> Most configurations are built with direct init construction (see [Configuration Patterns](https://alastairlundy.github.io/CliInvoke/docs/guides/choosing-invocation-pattern)). The builder path is for argument escaping, user credentials, and resource policy features.

> [!NOTE]
> Child output is decoded as UTF-8 by default. Legacy Windows tools that emit OEM or ANSI code-page text need their encodings set explicitly, through the `StandardOutputEncoding`/`StandardErrorEncoding` init properties or the builder's `SetEncoding` method, or captured output comes back as mojibake. See the [troubleshooting guide](https://alastairlundy.github.io/CliInvoke/docs/guides/troubleshooting).

### Choosing between `Arguments` and `ArgumentList`

`ProcessConfiguration` accepts command-line arguments in two ways:

- **`Arguments`** is a preformatted command-line string. CliInvoke passes it to the process
  (or to a shell composition) exactly as written. It does not keep the values inside it
  separate: any delimiter the consuming shell recognises, a space on the POSIX path, splits
  the text into separate arguments. Quoting and escaping inside this string are the caller's
  responsibility.
- **`ArgumentList`** holds one value per entry, for example a single file name. Each entry is
  delivered to the target as exactly one argument, quoted or escaped per shell by the library.
  This is the form to use when a value must arrive unchanged, whatever characters it contains.

When `ArgumentList` is non-empty it takes precedence over `Arguments`.

Example. A caller wants `safe.txt --overwrite` to arrive as **one** file name. Passing it as
a single `ArgumentList` entry does that. Passing the same text in `Arguments` does not; the
shell splits it at the space:

```text
Argument count: 2
argv[1] = <safe.txt>
argv[2] = <--overwrite>
```

(The expected result for a single-argument call is `Argument count: 1`,
`argv[1] = <safe.txt --overwrite>`.)

Migration one-liner: a single value currently placed in `Arguments` belongs in `ArgumentList`
as one entry.

## Middleware

CliInvoke's `ProcessInvoker` supports an optional **middleware** system that lets you plug cross-cutting concerns, such as logging, validation, platform selection, and retries, around the process pipeline without changing how you call it. Middleware wraps the terminal pipeline in the order you register, and call sites (`ExecuteAsync`, `ExecuteBufferedAsync`) remain identical.

Built-in middleware includes `UseLogging`, `UsePostExitValidation`, `UseRetryPolicy`, `UseOutputTruncation`, `UsePowerShell`, `UseCmd`, and `UseDefaultShell`. Middleware can be configured by hand or through DI via the `IProcessMiddlewareBuilder` callback in `AddCliInvoke`. `UsePowerShell`/`UseCmd`/`UseDefaultShell` also require registering the Specializations middleware types via `AddCliInvokeSpecializations()` from the `CliInvoke.Specializations` package. See that package's README.

For the full guide, constructor details, the `IProcessMiddleware` contract, DI configuration, result ownership, and the result-swap rule, see the **[Middleware Guide](https://alastairlundy.github.io/CliInvoke/docs/guides/middleware/)**.

> [!NOTE]
> Runners are identified by file name. Invoke shell runners by their canonical names (`cmd.exe`, `pwsh`/`powershell`); a renamed shell binary is treated as an ordinary target and receives tokenized delivery, and shell-specific composition and its validation do not apply.

## Resource Disposal

> [!IMPORTANT]
> CliInvoke has four **Resource-Owning Types** that implement `IDisposable` and **must** be disposed after use to avoid resource leaks (open pipe handles, kernel handles, and pinned `SecureString` buffers):
>
> | # | Type                    | What it owns                                                      |
> |---|-------------------------|-------------------------------------------------------------------|
> | 1 | `IExternalProcess`      | Underlying `System.Diagnostics.Process` (pipes, handles, threads) |
> | 2 | `UserCredential`        | `SecureString` password buffer                                    |
> | 3 | `UserCredentialSpec`  | `SecureString` password buffer staged for `Build()`               |
> | 4 | `ProcessConfigurationBuilder` | The `UserCredentialSpec` it created. `Dispose()` disposes only that spec (and its staged `SecureString`), never caller-supplied `Credential`/`StandardInput` |
>
> Always wrap these four types in `using` or `await using` statements.
>
> For `ProcessConfigurationBuilder`, the user remains responsible for disposing any `Credential` and `StandardInput` they supply to it. The builder does not dispose caller-provided credential/stdin resources.
>
> `ProcessConfiguration` is a plain immutable value object and does **not** implement `IDisposable`. The `StandardInput` (`StreamWriter`) and `UserCredential` you place inside it remain **your** responsibility to dispose. CliInvoke never disposes them on your behalf.
>
> A fifth public type, `ProcessExceptionInfo<TProcessResult>`, implements `IDisposable` but owns nothing. Its `Dispose()` is a no-op, and it never disposes the `Credential` it exposes, which stays the shared, caller-owned reference from the originating `ProcessConfiguration`. It is not a Resource-Owning Type, so it needs no disposal.

For the full disposal reference, ownership rules, disposal patterns, and a checklist, see the **[Resource Disposal Guide](https://alastairlundy.github.io/CliInvoke/docs/guides/resource-disposal/)**.

> [!NOTE]
> Middleware does not change these rules. A middleware chain returns the process result **un-disposed** to the caller, so the disposal contract described above applies exactly as it does without middleware. See **[Middleware](#middleware)** for the result-ownership note.

## Documentation

Full documentation is available in the [CliInvoke Developer Site](https://alastairlundy.github.io/CliInvoke/). Pick the path that fits you:

| Who you are                                                        | Start here                                                                                                                                                                                               |
|--------------------------------------------------------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| **Beginner**, "I just need to run a command"                      | [Quickstart](https://alastairlundy.github.io/CliInvoke/docs/getting-started-quickstart) → [Choosing your Invocation Pattern](https://alastairlundy.github.io/CliInvoke/docs/guides/choosing-invocation-pattern)                                                              |
| **Professional Developer**, "I'm building a testable app with DI" | [Getting Started](https://alastairlundy.github.io/CliInvoke/docs/getting-started/) → [Configuration](https://alastairlundy.github.io/CliInvoke/docs/guides/configuration)                                                                                                     |
| **Power User**, "I need full lifecycle control"                   | [Choosing your Invocation Pattern → IExternalProcess](https://alastairlundy.github.io/CliInvoke/docs/guides/choosing-invocation-pattern#iexternalprocess--power-user-lifecycle-control) → [Architecture](https://alastairlundy.github.io/CliInvoke/docs/guides/architecture) |

Other guides: [Troubleshooting](https://alastairlundy.github.io/CliInvoke/docs/guides/troubleshooting), [Migration Guides](https://alastairlundy.github.io/CliInvoke/docs/migration-guides/), [Building from Source](https://alastairlundy.github.io/CliInvoke/docs/building-cliinvoke/)

## How to Build CliInvoke's code

Please see [building-cliinvoke.md](https://alastairlundy.github.io/CliInvoke/docs/building-cliinvoke/) for how to build CliInvoke from source.

## How to Contribute to CliInvoke

Please see the [CONTRIBUTING.md file](CONTRIBUTING.md) for code and localisation contributions.

If you want to file a bug report or suggest a potential feature to add, please check out
the [GitHub issues page](https://github.com/alastairlundy/CliInvoke/issues/) to see if a similar or identical issue is
already open.
If there isn't already a relevant issue filed,
please [file one here](https://github.com/alastairlundy/CliInvoke/issues/new) and follow the respective guidance from
the appropriate issue template.

## License

CliInvoke is licensed under the MPL 2.0 license. You can learn more about it [here](https://www.mozilla.org/en-US/MPL/)

Should your project incorporate CliInvoke, ensure that the full text of CliInvoke's LICENSE.txt is either incorporated
into your third-party licenses TXT file or provided as a distinct TXT file within your project's repository.

### CliInvoke Assets

The CliInvoke icon is a separately-owned asset and is **not** licensed under MPL-2.0 like
the rest of the codebase.

If you fork CliInvoke and re-distribute it, please replace the icon with your own artwork
unless you have written permission from the maintainer. To request permission, open a
[GitHub issue](https://github.com/alastairlundy/CliInvoke/issues/new) tagged `asset-license`.

## Star History

<a href="https://www.star-history.com/?repos=alastairlundy%2Fcliinvoke&type=date&legend=top-left">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=alastairlundy/cliinvoke&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=alastairlundy/cliinvoke&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=alastairlundy/cliinvoke&type=date&legend=top-left" />
 </picture>
</a>

## Acknowledgements

### Projects

Thanks to these projects:

* [CliWrap](https://github.com/Tyrrrz/CliWrap/) for inspiring this project
* [Polyfill](https://github.com/SimonCropp/Polyfill) for simplifying TFM support

For more information, please see
the [THIRD_PARTY_NOTICES file](https://github.com/alastairlundy/CliInvoke/blob/main/THIRD_PARTY_NOTICES.txt).
