---
name: generate-process-configuration
description: Guidance on creating ProcessConfiguration objects with init construction (the v3 default) or IProcessConfigurationBuilder for advanced scenarios such as argument escaping, user credentials, and resource policy callbacks. USE FOR guidelines on configuring ProcessConfiguration objects, including arguments, working directory, target file path, encodings, and redirection setup. DO NOT USE FOR executing the resulting configuration.
compatibility: Requires one or more CliInvoke NuGet packages (such as CliInvoke.Core, CliInvoke, or CliInvoke.Specializations)
targets: CliInvoke 3.x (spec API)
---
# Generate Process Configuration

## When to Use
- When creating a `ProcessConfiguration` instance with init construction (the v3 default) or `IProcessConfigurationBuilder` for advanced flows, to pass to an invoker.
- When configuring arguments, working directory, target file path, encoding, standard input, or output redirection.
- When deciding between buffered output capture and direct process execution.
- When auditing existing builder code for missing `.Build()` calls or missing redirection setup.

## When not to use
- When executing the resulting configuration. This skill covers *building* the configuration, not running it. For execution, load `select-execution-pattern` to choose an invoker.
- When managing disposal of `ProcessConfiguration`, load `implement-resource-lifecycle` instead.
- When migrating from v2-style code to v3, load `v2-to-v3-migration`.

## Mental Model: Stage 1 of the Process Invocation Pipeline

In CliInvoke v3, process invocation is modelled as a four-stage pipeline: **Configuration → Invoke → OS Process → Result**.
`ProcessConfiguration` is **Stage 1**, pure, value-bearing data describing *what* to run and *how* to start it. The invoker (Stage 2) reads it and never mutates it, with the single exception of platform middleware (`UsePowerShell` / `UseCmd`), which substitutes the command that runs inside the wrapped shell. Build the configuration correctly here and the rest of the pipeline is deterministic.

## Core Workflow

Use init construction for most configurations:
1. Create `ProcessConfiguration` with a convenience constructor or object initializer, and set `TargetFilePath`.
2. Set init-only properties such as `ArgumentList`, `Arguments`, `WorkingDirectoryPath`, `OutputRedirection`, environment variables, or encodings.
3. Pass the completed configuration to the invoker.

Use `IProcessConfigurationBuilder` (typically via `ProcessConfigurationBuilder`) only when you need argument escaping (`ArgumentsSpec`), `UserCredentialSpec` credential staging, or resource policy callbacks (`ProcessResourcePolicySpec`):
1. Instantiate the builder or resolve `IProcessConfigurationBuilder` from DI.
2. Apply the configuration calls.
3. Call `.Build()` to produce the final `ProcessConfiguration` object.

## Key Implementation Guidelines

### 1. Init Construction Is the Default
Create `ProcessConfiguration` directly with init-only properties. The convenience constructor covers target path plus arguments; the parameterless constructor with an object initializer covers additional properties. Set `TargetFilePath` and any output redirection explicitly when using the parameterless constructor.

### 2. Always Call `.Build()` When Using the Builder
When you use `IProcessConfigurationBuilder`, it is a factory for the configuration model. You cannot pass the builder itself to an invoker; call `.Build()` to generate the `ProcessConfiguration` instance required for execution.

### 3. Setting Arguments
- On init construction, set `ArgumentList` for pre-tokenized arguments or `Arguments` for a preformatted command-line string. `ArgumentList` takes precedence when non-empty.
- On the builder, use `.SetArguments(string)` or `.SetArguments(IEnumerable<string>)`.
- When providing a list of arguments through the builder, CliInvoke handles the correct escaping/quoting based on the platform. Use `ConfigureArguments(Action<ArgumentsSpec>)` when you need per-argument escaping control.

### 4. Setting Redirection and Standard Input
- **For Buffered Results:** Set `OutputRedirection = true`, or call `.SetOutputRedirection(true)` on the builder.
- **For Standard Input:** Set the `StandardInput` init property. `StandardInput` and `SetStandardInputPipe(StreamWriter)` are marked obsolete with diagnostic `CLIINV0001` ahead of the v4 `PipeSource` replacement; see ADR 0004. Use init construction rather than the obsolete `SetStandardInputPipe` builder method. For v4 migration, the replacement is `PipeSource.FromStream`, for example `PipeSource.FromStream(streamWriter.BaseStream)`.

### 5. Working Directory and Target File
- Set `WorkingDirectoryPath` and `TargetFilePath` directly on `ProcessConfiguration`.
- On the builder, use `.SetWorkingDirectory(string)` and the constructor or `.SetTargetFilePath(string)`.
- If the target executable is not in the system PATH, specify the full path.

## Common Pitfalls

| Pitfall | Solution |
| :--- | :--- |
| Forgetting `.Build()` | Call `.Build()` to generate the `ProcessConfiguration` instance required for execution; you cannot pass the builder itself to an invoker. |
| Missing Redirection | Set `OutputRedirection = true` (or `SetOutputRedirection(true)` on the builder) when using `ExecuteBufferedAsync` to avoid empty outputs or errors. |
| Using the obsolete `SetStandardInputPipe` builder method | Set `StandardInput` with init construction instead; see ADR 0004 for the v4 `PipeSource` migration. |
| Improper String Concatenation | Use `IEnumerable<string>` for arguments instead of manually concatenating them into a single string to ensure safer and more idiomatic platform-handling. |

For implementation examples, see:
* [How to configure using Builders](./references/ConfiguringWithBuilders.md)
* [How to set values](./references/SettingValues.md)

This is a pure knowledge skill and does not invoke external tools.
