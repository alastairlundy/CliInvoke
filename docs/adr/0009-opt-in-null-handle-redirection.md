# ADR 0009: Opt-in null-device standard-handle redirection supersedes one item on the ADR 0008 decline list

- Status: accepted
- Date: 2026-12-18
- Record: `IMPLEMENTATION-CliInvoke-null-handle-redirection.md`

## Context

ADR 0008 recorded a bounded adoption of .NET 11 `System.Diagnostics.Process` APIs and a decline list. The declined items included `ProcessStartInfo.InheritedHandles`, std-handle pre-spawning, `ProcessStartInfo.StartDetached`, `Process.StartAndForget`, and the `Process.RunAndCaptureTextAsync`/`Run*` and `ReadAll*` capture-text helpers. ADR 0008 says a future contributor should not re-propose any of them without a new decision. This ADR is that new decision for exactly one item: std-handle pre-spawning, limited to an opt-in null-device use.

Two independent reviews of CliInvoke 3.2.0 found the same gap. `ProcessConfiguration` offered only two dispositions for a child's standard handles: inherit them or redirect them into pipes. A fire-and-forget child launched from a captured-output context, such as command substitution on Unix or a harness pipe, inherits the launcher's handles. The child keeps the launcher's write ends open, so it blocks downstream EOF until it exits, and its output can bleed into the launcher's captured output.

The available workaround is a shell wrapper that redirects the child's handles to the null device. That reintroduces the quoting hazards the verbatim argument list exists to prevent, because the shell re-parses composed command text instead of receiving each argument as literal data. ADR 0005 records why the argument list is verbatim, and `GLOSSARY.md` defines this as Shell Wrapping.

CliInvoke targets `net10.0` and `net11.0`. The .NET 11 runtime exposes `File.OpenNullHandle` and the `ProcessStartInfo.StandardInputHandle`, `StandardOutputHandle`, and `StandardErrorHandle` properties needed for the wiring. The `net10.0` runtime has no equivalent path without reimplementing the spawn plumbing that ADR 0008 keeps on the shared-source leg.

## Decision

1. Add an opt-in `ProcessConfiguration` init property `NullStandardHandles` (bool, default `false`). When `true`, the child's stdin, stdout, and stderr are connected to the null device (`NUL` on Windows, `/dev/null` on Unix) instead of being inherited or redirected into pipes. stdin becomes empty input with immediate EOF; stdout and stderr go nowhere, so nothing holds the launcher's captured pipes open.
2. Wire the knob once in the control-adapter seam so every launch path honors it: the `CliRun` facade, the `IProcessInvoker` middleware pipeline, and the `IExternalProcess` bypass. It changes only handle wiring, never process lifetime or session membership.
3. Implement the capability on the `net11.0` leg only. Compile the property and its validation out on `net10.0`, so `net10.0` callers fail at compile time rather than getting a runtime error or a shell-based approximation.
4. Throw `ArgumentException` at construction for contradictory combinations: `NullStandardHandles` together with `OutputRedirection`, with `RedirectStandardInput` or a non-null `StandardInput`, or with `UseShellExecution`. Buffered entry points also reject a null-handle configuration before launching a child: the `ProcessConfiguration` overload of `RunBufferedAsync` and `ExecuteBufferedAsync` throw `ArgumentException` for one. Those overloads do not require `OutputRedirection` to be set on the configuration, so construction validation alone cannot reject the shape. The shared invocation pipeline enforces the rejection at its terminal, after any middleware has run, so a configuration that reaches buffered capture with null handles never starts a child whose output would be discarded.
5. Supersede exactly one item on ADR 0008's decline list: std-handle pre-spawning, for this opt-in null-device use. The rest of the decline list stays intact. `StartDetached`, `InheritedHandles`, `Process.StartAndForget`, and the capture-text helpers remain declined and still require a new decision before they are proposed.

## Consequences

**Positive**

- Fire-and-forget children launched from captured-output contexts no longer hold the launcher's pipes open, so downstream EOF arrives when the launcher exits.
- Callers get the behavior through a configuration knob and the verbatim argument list, with no shell wrapper and no re-parsing of command text.
- The `false` default leaves existing invocations unchanged.

**Negative**

- The capability exists on `net11.0` only. A consumer targeting `net10.0` cannot use it and gets a compile error if they write it.
- One decline-list item is reversed, which narrows ADR 0008's role as a standing reviewer citation for that item.
- Nulling all three handles together gives no per-handle control. A caller who wants only stdout nulled has no option here.

**Mitigations**

- The supersede scope covers std-handle pre-spawning for this opt-in use only. The other declined items keep their standing.
- ADR 0008 and this ADR cross-reference each other, so a reviewer reading either one finds the exception.
- `net10.0` callers get a compile-time failure with no silent fallback. The shell-wrapper approximation was rejected because it reintroduces the quoting hazards.
- The existing suspend/resume resource-policy behavior stays unchanged.

## Alternatives considered

- **Keep the decline and rely on a shell wrapper.** Rejected: the shell re-parses composed text, restoring the quoting hazards that the verbatim argument list exists to prevent.
- **Adopt `InheritedHandles` or `Process.StartAndForget` alongside this knob.** Rejected: both remain on ADR 0008's decline list. They change process lifetime or compete with `CliRun.FireAndForget`, which this feature does not do.
- **Implement the capability on `net10.0` as well.** Rejected: it would require reimplementing the runtime spawn path that ADR 0008 keeps on the shared-source leg, or falling back to a shell wrapper with its quoting hazards.
- **Per-handle disposition through an enum or separate knobs.** Rejected: the motivating cases want all three handles disconnected. Per-handle control can be an additive API later.
