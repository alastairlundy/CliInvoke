# ADR 0008: .NET 11 Process APIs are adopted per pain point, inside the adapter seam, with a decline list

- Status: accepted
- Date: 2026-12-05
- Record: `docs/IMPLEMENTATION-CliInvoke_Improvement_Report.md`, Part 3 (the .NET 11 decision ledger was removed from the repository)
- Note: ADR 0009 supersedes one item on this ADR's decline list, std-handle pre-spawning, for the opt-in null-device redirection use. The other declined APIs remain declined.

## Context

.NET 11 added `System.Diagnostics.Process` APIs that overlap CliInvoke's own: the `Run` and capture-text helpers, `StartAndForget`, `StartDetached`, `InheritedHandles`, `Signal(PosixSignal)`, `TryGetProcessById`, `ProcessExitStatus` introspection, `ProcessStartInfo.StartSuspended`, and `SafeProcessHandle.Resume()`. CliInvoke already owns launch, wait, capture, fire-and-forget, detach-adjacent, and signal behavior. Adopting the whole set would duplicate the library's public API and rewrite the pipeline's launch and wait plumbing. Adopting nothing would leave real pain points unsolved. The sharpest one is the race between process start and applying a `ProcessResourcePolicy` on Windows and macOS, where a child can run briefly before its policy is applied.

The .NET 11 enablement session resolved this as a bounded adoption posture (D007 in the removed ledger), an internal start-suspended flow (D008), and an adopted-versus-declined API set (T003). This ADR records those outcomes durably, because the ledger that held them no longer exists in the repository.

## Decision

1. Adoption is bounded per pain point. The pipeline's launch and wait plumbing is not rewritten, and there is no blanket decline.
2. Adopted APIs live inside the adapter layer and `ProcessWrapper`, the per-OS, per-leg seam, guarded by `#if NET11_0`:
   - On Windows and macOS, children start with `ProcessStartInfo.StartSuspended`, the resource policy is applied through the control adapter, and the child is then resumed. The child is always resumed, including when applying the policy throws, so a failed policy application never leaves a suspended child.
   - `Process.Signal(PosixSignal)`, `Process.TryGetProcessById`, `ProcessExitStatus` introspection (`TryWaitForExitStatus`), and handle-based kill, signal, and wait calls replace raw P/Invoke at the adapter sites.
3. The declined APIs stay declined: the `Process.RunAndCaptureTextAsync`/`Run*` family, the `ReadAll*` helpers, `Process.StartAndForget`, and `ProcessStartInfo.StartDetached` compete with APIs `CliRun` and the buffered mode already own. `ProcessStartInfo.InheritedHandles` and std-handle pre-spawning are out of scope. A future contributor should not re-propose them without a new decision.
4. No new public API goes on `IExternalProcess` or `ExternalProcess`, and suspend/resume stays private. Every adopted site behaves identically on `net10.0` because the shared-source path is unchanged.
5. Language level and adoption are independent. The `net10.0` leg compiles as C# 14 and the `net11.0` leg as C# 15 through per-TFM MSBuild defaults; no explicit `LangVersion` pin is needed in `src/`, and no preview-gated feature (union types, closed hierarchies) is used in `src/` or `tests/`.

## Consequences

**Positive**

- No duplicate convenience APIs. `CliRun.RunBufferedAsync` and `CliRun.FireAndForget` remain the one way to do what they do.
- The adoption diff is small and sits in the files where per-OS behavior already branches, so per-leg parity is testable on both TFMs.
- The start-to-policy race is closed on Windows and macOS, and the always-resume guard means a policy failure cannot strand a suspended child.
- The decline list gives reviewers a citation when the same APIs are proposed again.

**Negative**

- The `net10.0` leg keeps the P/Invoke paths, so the adapters maintain two mechanisms for signal and exit-status work.
- Linux and FreeBSD children cannot start suspended (the runtime rejects it), so the resource-policy race stays solved only on Windows and macOS; those platforms keep the `kill(SIGSTOP)`/`kill(SIGCONT)` P/Invoke path.
- Callers who want the BCL convenience APIs get them from CliInvoke on neither leg, by design.

**Mitigations**

- The dual mechanisms sit inside the existing per-OS adapters rather than in new files, so maintenance cost stays bounded.
- The suspend/resume flow shipped in 3.2.0 with the always-resume guard covered by `StartSuspendedTests`, `ResumeExitedGuardTests`, and `SetResourcePolicyExitRaceTests`.

## Alternatives considered

- **Adopt the full set of .NET 11 Process APIs.** Rejected: `StartAndForget` and `StartDetached` would compete with `CliRun.FireAndForget` and the bypass pattern, and the capture-text helpers would compete with the buffered mode.
- **Blanket decline.** Rejected: it leaves the start-to-policy race unsolved on the platforms where it bites, for no benefit beyond a smaller diff.
- **Stream events on `IExternalProcess` as part of the adoption.** Rejected separately in the v4 semantics session (D015); streaming stays on the pipeline, and the bypass pattern stays un-widened.
