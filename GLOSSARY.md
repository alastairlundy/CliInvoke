# CliInvoke Glossary

This document provides a glossary and architectural mapping of the CliInvoke domain. It is intended to ensure consistency across the codebase and provide unambiguous definitions for agents and developers.

## Core Concepts

### Resource-Owning Type
A type within the library that manages unmanaged OS resources (such as pipes, file handles, or process threads) or contains sensitive data in memory (such as `SecureString`). Because these resources are not managed by the .NET Garbage Collector, they require explicit lifecycle management.

### Process Invocation Pipeline
A layered interceptor pattern used to execute cross-cutting concerns (e.g., logging, path resolution, result validation) around the execution of an external process. The pipeline wraps the core process orchestration, allowing modifications to the configuration before execution and modifications to the result after execution.

### Process Invocation Context
The state-bearing object passed through the Process Invocation Pipeline. It encapsulates the requested configuration, the execution mode (Basic, Buffered, or Piped), and the resulting process output. It is the single source of truth for middleware to communicate changes and state across the pipeline.

### Invocation Capability

A parameter of the invocation contract that the caller states for the invocation to mean what they intend (e.g., validation rules, truncation cap). Distinct from a middleware concern: cross-cutting behavior composed around the invocation that the caller could omit without changing the invocation's meaning (e.g., logging, retry).


### Null-Handle Redirection

An invocation state in which the child's three standard handles (stdin, stdout, stderr) are connected to the null device (`NUL` / `/dev/null`) instead of being inherited or redirected into pipes. Opted in via `NullStandardHandles` on a **Process Configuration**; it changes only handle wiring, never process lifetime or session membership.
_Avoid_: Detach (reserved for independent-lifetime/session semantics), discard, silent redirection.

### Shell Wrapping

The act of running a command inside a shell interpreter (PowerShell, CMD, or a POSIX shell). A shell-wrapping flow resolves the shell, escapes the command's target and arguments so they are treated as literal data rather than shell syntax, composes the inner command, and rewrites the process configuration. The shell executes the original command. Shell wrapping is a middleware concern, not an Invocation Capability: the caller could omit it without changing what the invocation means.

### Runner process

A process that executes another process on its behalf, supplying its own target and arguments around the inner command, as a shell interpreter (PowerShell, CMD) or an elevation tool (`sudo`, `runas`) does. The term names the role a process plays in an invocation, not the executable: the same program can be a runner process in one invocation and a plain target in another.

### Runner Configuration

The `ProcessConfiguration` used by a Runner process to execute another process. CliInvoke provides `IRunnerConfigurationFactory` and `RunnerConfigurationFactory` to create a Runner Configuration.

### Non-shell runner process

A runner process that executes its target by forwarding arguments verbatim to it rather than re-parsing them as shell syntax (`sudo`, `runas`). Contrasted with a shell runner process (PowerShell, CMD), whose interpreter re-parses composed text.

### Configuration Derivation

The act of producing a new configuration from an existing one, preserving all member values except a stated delta. Derived configurations share resource-owning members by reference; disposal remains the caller's responsibility.

### Arguments string vs ArgumentList

`Arguments` is a preformatted command-line string: it is delivered as written, and the values
inside it are not kept separate. A space splits them at the shell. `ArgumentList` keeps each
value separate: one entry, one argument. When `ArgumentList` is non-empty it takes precedence
over `Arguments`. The splitting behaviour of the string form is specified behaviour, not a
defect. The full decision record is `docs/adr/0005-arguments-preformatted-string.md`.

## Versioning Terms

### v2-style code

Code that a v3 migration must change: (a) it uses APIs of the prior major version (v2) that v3 removed or changed, or (b) it defaults to v3-advanced construction styles, reaching for `ProcessConfigurationBuilder` by habit where init construction is the v3 default. Deliberate advanced-builder usage (argument escaping, `UserCredentialSpec`/resource-policy callback flows) is not v2-style.

## Architectural Patterns

For detailed definitions, target audiences, and usage examples of the architectural patterns used in CliInvoke, refer to **[DESIGN_PATTERNS.md](DESIGN_PATTERNS.md)**.

## Design Decisions

### 1. Resolution order rationale

`FilePathResolver.ResolveFilePath` tries PATH first, then falls back to a single-level, non-recursive search of the inferred base directory (the current working directory when no directory can be inferred). This order is a performance contract: PATH lookup is a fast environment-variable read and covers the common case; the directory fallback is slow and rare. Reordering the two strategies requires a new decision record. Recursion was deliberately removed: walking the whole subtree from the base directory was an over-broad-match/DoS surface when that directory is large or attacker-influenced.

### 2. Get-prefix vs Enumerate-prefix convention

`GetPathFileExtensions` returns `string[]`; `EnumeratePathDirectories` returns `IEnumerable<string>?`. The asymmetry is intentional and performance-driven, not technical debt. The `Get`-prefix signals a materialised array (cheap repeated access, expensive re-enumeration); the `Enumerate`-prefix signals lazy enumeration (cheap to re-iterate, expensive to materialise). Do not "fix" the naming to match.

### 3. Lowercasing contract for `GetPathFileExtensions`

Custom resolvers overriding `GetPathFileExtensions` must return lowercased extensions. The base's default implementation lowercases in a single pass; the strategy loop uses the values as-is with no per-iteration `.ToLower()`. Returning raw (un-lowercased) extensions causes a silent runtime bug. The symptom is "no match found" for a case that should match.

### 4. Catch discipline for `Try*` methods

`FilePathResolver.TryResolveFilePath` catches `Exception`, not `FileNotFoundException`. This follows the .NET `Try*` convention: the method must never propagate an exception. The broader catch is required by convention, not by the current algorithm (which only throws `FileNotFoundException` from `LocateFileFromDirectory`). Direct implementers of `IFilePathResolver` must follow the same discipline.

### 5. `IFilePathResolver` lifetime convention in `AddCliInvoke`

`AddCliInvoke` registers `IFilePathResolver` with the same lifetime as the global `lifetime` parameter (default `Scoped`). The resolver is not special-cased. A stateless service does not automatically become `Singleton`. Users who want a different lifetime opt in via `UseCustomFilePathResolver<TResolver>(ServiceLifetime)`.

The same lifetime-matching rule applies to the `AddCliInvokeSpecializations` add-on (CliInvoke.Specializations package): it must be called with the same `ServiceLifetime` as `AddCliInvoke`, because its middleware lifetimes are matched to the invoker lifetime to avoid captive scoped-in-singleton dependencies.

## Result Model

### Canceled

A result-model state indicating the library terminated the process through its cancellation machinery (timeout or requested cancellation), rather than the process exiting on its own.

### Signal

The POSIX signal that terminated a process. Surfaced on Unix only; absent on Windows.

## Internal Visibility & Coupling

### InternalsVisibleTo grant (IVT grant)

An assembly-scoped grant (via `<InternalsVisibleTo>` in a `.csproj` or `InternalsVisibleToAttribute`) by which one CliInvoke package exposes all of its internal types to a named friend assembly.

### Cross-package coupling point

A dependency where one CliInvoke package consumes another package's internal types through an IVT grant, so a change to the internal can break the consuming package.

### Polyfill leakage

The failure mode where a granting package's internal helper types (e.g., Guard/Ensure/polyfill extensions) appear in the signatures of IVT-exposed internals, so the consuming package cannot resolve them and fails to compile; a small internal tweak then ripples errors across downstream packages.

### Entrypoint package

One of the CliInvoke packages (Core, CliInvoke, Specializations) that provides a distinct consumer entrypoint into the ecosystem; by design it may require limited internal access to other packages.

