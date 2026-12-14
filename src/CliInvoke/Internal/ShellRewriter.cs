/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System.Linq;
using System.Text;

namespace CliInvoke.Internal;

/// <summary>
///     Owns escaping-by-shell-kind, inner-command composition, and configuration
///     rewriting for shell-wrapped process invocations.
/// </summary>
/// <remarks>
///     The <c>RunnerConfigurationFactory</c> and shell middleware delegate their
///     escape-plus-compose logic here so that the duplicated wiring collapses onto
///     one testable module. The non-shell runner path must not enter this type.
/// </remarks>
internal static class ShellRewriter
{
    /// <summary>
    ///     Escapes a value so it is treated as literal data inside a PowerShell
    ///     <c>-Command</c> string.
    /// </summary>
    /// <remarks>
    ///     Backtick-escapes command chaining (<c>;</c>, <c>|</c>, <c>&amp;</c>),
    ///     grouping and redirection (<c>(</c>, <c>)</c>, <c>{</c>, <c>}</c>,
    ///     <c>&lt;</c>, <c>&gt;</c>), subexpression and variable expansion
    ///     (<c>$(...)</c>, <c>$var</c>), quotes, and the escape character itself.
    ///     Newlines are encoded as <c>`n</c>; bare carriage returns are dropped.
    /// </remarks>
    /// <param name="value">The raw argument value to escape.</param>
    /// <returns>The escaped value, safe to embed in a PowerShell command.</returns>
    internal static string EscapeForPowerShell(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        StringBuilder builder = new(value.Length + 16);

        foreach (char c in value)
        {
            switch (c)
            {
                // PowerShell escape character is the backtick.
                case '`':
                case '$':
                case ';':
                case '|':
                case '&':
                case '(':
                case ')':
                case '{':
                case '}':
                case '<':
                case '>':
                case '"':
                case '\'':
                    builder.Append('`').Append(c);
                    break;
                case '\n':
                    builder.Append('`').Append('n');
                    break;
                case '\r':
                    // Drop bare carriage returns; they would otherwise terminate the line.
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Escapes a value so it is treated as literal data inside a POSIX shell
    ///     <c>-c</c> string.
    /// </summary>
    /// <remarks>
    ///     Backslash-escapes the POSIX metacharacters: substitution and quoting
    ///     (<c>\</c>, <c>$</c>, <c>`</c>, <c>"</c>, <c>'</c>), chaining and
    ///     redirection (<c>;</c>, <c>&amp;</c>, <c>|</c>, <c>&lt;</c>, <c>&gt;</c>),
    ///     grouping and globbing (<c>(</c>, <c>)</c>, <c>{</c>, <c>}</c>, <c>*</c>,
    ///     <c>?</c>, <c>[</c>, <c>]</c>), and expansions active in some shells
    ///     (<c>!</c>, <c>~</c>, <c>#</c>). Newlines and bare carriage returns are
    ///     dropped.
    /// </remarks>
    /// <param name="value">The raw argument value to escape.</param>
    /// <returns>The escaped value, safe to embed in a POSIX shell command.</returns>
    internal static string EscapeForPosixShell(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        StringBuilder builder = new(value.Length + 16);

        foreach (char c in value)
        {
            switch (c)
            {
                // POSIX shell escape character is the backslash.
                case '\\':
                case '$':
                case '`':
                case '"':
                case '\'':
                case '!':
                case '&':
                case '|':
                case ';':
                case '(':
                case ')':
                case '<':
                case '>':
                case '{':
                case '}':
                case '[':
                case ']':
                case '~':
                case '#':
                case '*':
                case '?':
                    builder.Append('\\').Append(c);
                    break;
                case '\n':
                    // A bare newline would terminate the shell command; drop it.
                    break;
                case '\r':
                    // Drop bare carriage returns.
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Escapes a value so it is treated as literal data on the
    ///     <c>cmd.exe /c</c> command line, and remains literal data when the
    ///     composed command is re-parsed by the child once more (a nested
    ///     <c>cmd.exe</c> child, or a batch file's <c>%*</c>-style expansion).
    /// </summary>
    /// <remarks>
    ///     Each metacharacter (<c>&amp;</c>, <c>|</c>, <c>&lt;</c>, <c>&gt;</c>,
    ///     <c>%</c>, <c>!</c>, <c>^</c>) is written as three carets followed by
    ///     the character; embedded quotes are doubled (<c>""</c>) and bare
    ///     newlines are dropped. Two caret levels are consumed before the literal
    ///     character reaches the child: one by the <c>cmd /c</c> quote-strip and
    ///     caret-removal pass, one by the child's own parse, so a triple resolves
    ///     to the literal character. Re-parse chains nested deeper than that are
    ///     outside the guarantee. Delayed expansion only re-scans the text when
    ///     the caller supplies <c>/V:on</c>; without it the escaped exclamation
    ///     mark resolves to the literal character.
    /// </remarks>
    /// <param name="value">The raw argument value to escape.</param>
    /// <returns>The escaped value for embedding in a cmd command whose wrapped
    /// child re-parses the composed text at most once more; see remarks for the
    /// scope of that guarantee.</returns>
    internal static string EscapeForCmd(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        StringBuilder builder = new(value.Length + 16);

        foreach (char c in value)
        {
            switch (c)
            {
                // cmd.exe escape character is the caret. Three carets allow the
                // escape to survive both the /c quote-strip caret-removal pass
                // and one child re-parse; see the remarks above.
                case '^':
                case '&':
                case '|':
                case '<':
                case '>':
                case '%':
                case '!':
                    builder.Append("^^^").Append(c);
                    break;
                case '"':
                    // A literal quote inside a quoted cmd token is written as "".
                    builder.Append('"').Append('"');
                    break;
                case '\n':
                case '\r':
                    // A bare newline would terminate the cmd command; drop it.
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Composes a target file path for embedding in a PowerShell <c>-Command</c>
    ///     script, as a double-quoted PowerShell string.
    /// </summary>
    /// <remarks>
    ///     Unlike <see cref="EscapeForPowerShell"/> (which targets unquoted command
    ///     context), only the characters that are significant <em>inside</em> a
    ///     double-quoted PowerShell string are backtick-escaped: the backtick, the
    ///     double quote, and <c>$</c> (variable/subexpression expansion). All other
    ///     characters, including <c>;</c>, <c>|</c>, <c>&amp;</c>, and parentheses,
    ///     are literal inside a quoted string and are passed through unmodified.
    /// </remarks>
    /// <param name="path">The raw target file path.</param>
    /// <returns>The path wrapped in double quotes, safe inside a PowerShell script.</returns>
    internal static string QuotePathForPowerShell(string path)
    {
        StringBuilder builder = new(path.Length + 2 + 8);

        builder.Append('"');

        foreach (char c in path)
        {
            switch (c)
            {
                case '`':
                case '"':
                case '$':
                    builder.Append('`').Append(c);
                    break;
                case '\n':
                case '\r':
                    // A bare newline would terminate the script line; drop it.
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        builder.Append('"');

        return builder.ToString();
    }

    /// <summary>
    ///     Composes a target file path for embedding in a POSIX shell <c>-c</c>
    ///     script, using single quotes. Single quotes preserve every character
    ///     literally in POSIX shells, so no backslash escaping is required except
    ///     for embedded single quotes, which are written using the standard
    ///     <c>'\''</c> close-escape-reopen sequence.
    /// </summary>
    /// <param name="path">The raw target file path.</param>
    /// <returns>The path wrapped in single quotes, safe inside a POSIX shell script.</returns>
    internal static string QuotePathForPosixShell(string path)
    {
        return "'" + path.Replace("'", "'\\''") + "'";
    }

    /// <summary>
    ///     Composes a target file path for a <c>cmd.exe /c</c> command line, as a
    ///     double-quoted token.
    /// </summary>
    /// <remarks>
    ///     cmd's quote handling is unusual: when its preserved-quote conditions are
    ///     not met (they cannot be met once special characters are present),
    ///     <c>cmd /c</c> strips the first and last quote characters of the command
    ///     line and re-parses the remainder unquoted, so the content must be safe
    ///     both inside and outside quotes. The path is therefore caret-escaped
    ///     using outside-quote semantics:
    ///     <list type="bullet">
    ///         <item>command separators and redirection (<c>&amp;</c>, <c>|</c>,
    ///         <c>&lt;</c>, <c>&gt;</c>), grouping parentheses, the caret itself,
    ///         <c>%</c>, and <c>!</c> (delayed expansion, <c>cmd /V:on</c>) are
    ///         caret-escaped; when delayed expansion is off (the default) the
    ///         escape resolves to the literal exclamation mark;</item>
    ///         <item>a <c>%VAR%</c> pair matching an existing variable name may
    ///         still be expanded by cmd's first parse phase, which runs before
    ///         caret processing and cannot be suppressed by quoting;</item>
    ///         <item>embedded double quotes are doubled (<c>""</c>), the cmd
    ///         convention for a literal quote inside a quoted token.</item>
    ///     </list>
    /// </remarks>
    /// <param name="path">The raw target file path.</param>
    /// <returns>The path as a quoted cmd token, safe on a <c>cmd /c</c> command line.</returns>
    internal static string QuotePathForCmd(string path)
    {
        StringBuilder builder = new(path.Length + 2 + 16);

        builder.Append('"');

        foreach (char c in path)
        {
            switch (c)
            {
                case '"':
                    // A literal quote inside a quoted cmd token is written as "".
                    builder.Append('"').Append('"');
                    break;
                case '^':
                case '&':
                case '|':
                case '<':
                case '>':
                case '(':
                case ')':
                // cmd processes carets after percent expansion, so a caret-escaped
                // percent/exclamation mark survives the unquoted re-parse as a
                // literal character (a "%VAR%" pair may still be expanded; see the
                // remarks above).
                case '%':
                case '!':
                    builder.Append('^').Append(c);
                    break;
                case '\n':
                case '\r':
                    // A bare newline would terminate the cmd command; drop it.
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        builder.Append('"');

        return builder.ToString();
    }

    /// <summary>
    ///     Rewrites a <see cref="ProcessConfiguration"/> by escaping and composing the
    ///     inner command for the specified shell kind and delivery method.
    /// </summary>
    /// <param name="source">The source configuration whose properties are forwarded.</param>
    /// <param name="shellTargetPath">
    ///     The executable path of the target process (may differ from
    ///     <paramref name="source"/>.<see cref="ProcessConfiguration.TargetFilePath"/>
    ///     when the target has already been resolved).
    /// </param>
    /// <param name="runnerArgs">
    ///     Optional runner-level arguments, including caller-owned shell switches
    ///     (e.g. <c>-Command</c>, <c>/c</c>, <c>-c</c>). For the
    ///     <see cref="ShellKind.PowerShell"/> and <see cref="ShellKind.Posix"/>
    ///     kinds these are tokenized into discrete argument-list entries placed
    ///     before the script entry; for the <see cref="ShellKind.Cmd"/> kind the
    ///     raw string is prepended to the composed command.
    /// </param>
    /// <param name="runnerArgumentList">
    ///     Optional discrete runner arguments. When non-empty, these take precedence
    ///     over <paramref name="runnerArgs"/> for the
    ///     <see cref="ShellKind.PowerShell"/> and <see cref="ShellKind.Posix"/>
    ///     kinds and are emitted verbatim, one entry each, before the script entry.
    /// </param>
    /// <param name="kind">The target shell for escaping and composition.</param>
    /// <param name="windowCreation">Whether to enable window creation for the spawned process.</param>
    /// <param name="useShellExecution">Whether to use shell execution for the spawned process.</param>
    /// <returns>
    ///     A plain <see cref="ProcessConfiguration"/> whose
    ///     <see cref="ProcessConfiguration.TargetFilePath"/> is the shell executable,
    ///     and whose arguments embody the escaped inner command for the requested delivery.
    /// </returns>
    [Pure]
    internal static ProcessConfiguration Rewrite(
        ProcessConfiguration source,
        string shellTargetPath, string runnerArgs,
        ShellKind kind,
        bool windowCreation, bool useShellExecution,
        IReadOnlyList<string>? runnerArgumentList = null)
    {
        // When ArgumentList is non-empty it takes precedence over Arguments (matching
        // ProcessConfiguration's delivery contract); each verbatim entry is escaped
        // individually for the target shell and joined into the composed command.
        // Otherwise, the legacy single Arguments string is escaped as a whole.
        switch (kind)
        {
            case ShellKind.PowerShell:
            {
                string safePath = QuotePathForPowerShell(
                    source.TargetFilePath);
                string safeArgs = source.ArgumentList.Count > 0
                    ? string.Join(" ", source.ArgumentList.Select(QuotePathForPowerShell))
                    : EscapeForPowerShell(source.Arguments);
                string script = string.IsNullOrWhiteSpace(safeArgs)
                    ? $"& {safePath}"
                    : $"& {safePath} {safeArgs}";

                IReadOnlyList<string> runnerArgList = runnerArgumentList is { Count: > 0 }
                    ? runnerArgumentList
                    : !string.IsNullOrWhiteSpace(runnerArgs)
                        ? ArgumentTokenizer.Tokenize(runnerArgs)
                        : [];

                List<string> argumentList = new(runnerArgList.Count + 1);
                argumentList.AddRange(runnerArgList);
                argumentList.Add(script);

                return ProcessConfigurationDerivation.Derive(
                    source,
                    b =>
                    {
                        b.SetTargetFilePath(shellTargetPath);
                        b.SetArguments(string.Empty);
                        b.SetArgumentList(argumentList);
                        b.EnableWindowCreation(windowCreation);
                        b.UseShellExecution(useShellExecution);
                    });
            }

            case ShellKind.Cmd:
            {
                string safePath = QuotePathForCmd(
                    source.TargetFilePath);
                string safeArgs = source.ArgumentList.Count > 0
                    ? string.Join(' ', source.ArgumentList.Select(QuotePathForCmd))
                    : EscapeForCmd(source.Arguments);
                string innerCommand = string.IsNullOrWhiteSpace(safeArgs)
                    ? safePath
                    : $"{safePath} {safeArgs}";

                string arguments = string.IsNullOrWhiteSpace(runnerArgs)
                    ? innerCommand
                    : $"{runnerArgs} \"{innerCommand}\"";

                return ProcessConfigurationDerivation.Derive(
                    source,
                    b =>
                    {
                        b.SetTargetFilePath(shellTargetPath);
                        b.SetArguments(arguments);
                        b.SetArgumentList([]);
                        b.EnableWindowCreation(windowCreation);
                        b.UseShellExecution(useShellExecution);
                    });
            }

            case ShellKind.Posix:
            {
                string safePath = QuotePathForPosixShell(
                    source.TargetFilePath);
                string safeArgs = source.ArgumentList.Count > 0
                    ? string.Join(' ', source.ArgumentList.Select(QuotePathForPosixShell))
                    : EscapeForPosixShell(source.Arguments);
                string script = string.IsNullOrWhiteSpace(safeArgs)
                    ? safePath
                    : $"{safePath} {safeArgs}";

                IReadOnlyList<string> runnerArgList = runnerArgumentList is { Count: > 0 }
                    ? runnerArgumentList
                    : !string.IsNullOrWhiteSpace(runnerArgs)
                        ? ArgumentTokenizer.Tokenize(runnerArgs)
                        : [];

                List<string> argumentList = new(runnerArgList.Count + 1);
                argumentList.AddRange(runnerArgList);
                argumentList.Add(script);

                return ProcessConfigurationDerivation.Derive(
                    source,
                    b =>
                    {
                        b.SetTargetFilePath(shellTargetPath);
                        b.SetArguments(string.Empty);
                        b.SetArgumentList(argumentList);
                        b.EnableWindowCreation(windowCreation);
                        b.UseShellExecution(useShellExecution);
                    });
            }

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(kind), kind, Resources.Exceptions_ShellRewriter_UnsupportedShellKind);
        }
    }
}