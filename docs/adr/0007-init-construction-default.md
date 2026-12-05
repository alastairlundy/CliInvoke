# ADR 0007: Init construction is the one configuration path; the factory is gone and the builder is the advanced path

- Status: accepted
- Date: 2026-12-05
- Ledger: `docs/decisions/DECISIONS-CliInvoke-v4-improvements.md` (D005, D006, D007, T005, T006)

## Context

Before v3 GA, callers reached a `ProcessConfiguration` through three paths: the `ProcessConfigurationFactory.Create` overloads, the `ProcessConfigurationBuilder`, and a `protected internal` 16-parameter constructor. The configuration's knobs were get-only properties, so the factory and the builder were the only paths that could set them. Validation lived outside the type: the factory checked the working directory, and the type itself checked nothing. Two list properties overlapped (`ArgumentsList` and `ArgumentList`), and equality had to reason about both. A caller who wanted a configuration had to know which surface validated, which escaped arguments, and which did neither. The v2 habit of reaching for the builder first made the smallest change require a builder; `GLOSSARY.md` names this "v2-style code".

The improvement-plan sessions resolved this as three decisions: the configuration object itself becomes the middle tier (D005), the factory is removed and its validation is rehomed onto the type (D006), and both land in v3 before GA with no deprecation ceremony (D007). The init mechanics (init-only setters, `required` `TargetFilePath`, `ArgumentList` merge) are T005, and the builder's fate is T006.

## Decision

1. `ProcessConfiguration` is directly constructible and is the one path for normal use. Its knobs are init-only properties, `TargetFilePath` is `required`, and the convenience constructor carries `[SetsRequiredMembers]`.
2. Validation lives on the type. Init accessors throw `ArgumentException` for a null or empty `TargetFilePath` and `DirectoryNotFoundException` when the working directory does not exist. This preserves the factory's semantics.
3. `ProcessConfigurationFactory` is removed outright in v3 GA, with no deprecation ceremony (D007). GA is the cutover; v3 GA ships the final construction shape.
4. `ArgumentsList` is merged into `ArgumentList` as an init-only property. Equality and hash codes keep the `ArgumentList` sequence semantics.
5. `ProcessConfigurationBuilder` stays for the flows that have no init equivalent: argument escaping, `UserCredentialSpec` flows, and the resource-policy callback. Its `Set*` methods delegate to the init properties where one exists. Docs position init construction as the default and the builder as the advanced path (T006).
6. The `EnvironmentVariables` init accessor coerces any supplied dictionary into the ordinal-sorted `ImmutableSortedDictionary`, preserving the documented snapshot and equality semantics.

## Consequences

**Positive**

- One construction path. A reader of any configuration knows where validation happened, because it happened on the type.
- `required` `TargetFilePath` gives a compile-time signal for the one member every invocation needs.
- The public API loses a redundant type, and `ArgumentsList` stops duplicating `ArgumentList`.
- The builder keeps the flows that init properties cannot express, so no capability was removed.

**Negative**

- The factory removal and the init conversion are breaking changes that landed at GA with no deprecation window. This was accepted while the API was still pre-GA; D007's no-ceremony rule begins at GA, and ADR 0004 records the later policy change for post-GA removals.
- Constructing a configuration with a working directory performs a `Directory.Exists` check, so construction does file system I/O. This is factory parity, accepted deliberately.

**Mitigations**

- The `site/docs` migration guide for 3.0.0 documents the factory removal and the `ArgumentsList` merge.
- The builder remains for advanced flows, so callers who relied on escaping or credential-spec flows keep a supported path.

## Alternatives considered

- **Keep the factory as convenience sugar.** Rejected: two paths with the same job means validation has two owners, and every doc page must explain when to use which.
- **Add a static configuration API to `CliRun`.** Rejected: it would turn the per-call facade from ADR 0003 into stateful global configuration, which I004 explicitly ruled out.
- **Convert `ProcessConfiguration` to a `record`.** Rejected for now (T005 constraint). Equality is hand-written today, and the conversion buys nothing that justifies the churn.
- **Remove the builder.** Rejected: argument escaping, `UserCredentialSpec` flows, and resource-policy callbacks have no init equivalent (T006).
