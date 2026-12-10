/*
    CliInvoke.Extensions
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CliInvoke.Extensions.Middleware.Logging;

/// <summary>
///     Middleware that logs process invocation entry, exit, and failure information.
/// </summary>
/// <remarks>
///     <para>
///         The <see cref="ILogger"/> is resolved via constructor injection from
///         the dependency injection container. When no logger is registered,
///         <see cref="NullLogger{T}.Instance"/> is used as a no-op fallback.
///     </para>
///     <para>
///         When the downstream pipeline throws, an error line containing the target file path
///         and the exception is logged before the exception is rethrown. The exit line is logged
///         only when the downstream pipeline completes with a result.
///     </para>
///     <para>
///     Sensitive argument values following the flags <c>--password</c>,
///         <c>--token</c>, and <c>--api-key</c> are automatically
///         redacted to <c>***</c> in log output. Whitespace, <c>=</c>, and
///         <c>:</c> separators are recognised. Values of one character or more
///         are redacted, including values that begin with <c>-</c>.
///     </para>
/// </remarks>
internal sealed partial class LoggingMiddleware : IProcessMiddleware
{
    private readonly ILogger<LoggingMiddleware> _logger;
    private readonly Func<string?, string>? _redactor;

    // Captured output uses the child program's line separator, which need not match the host's.
    // Splitting on both CR and LF handles '\n'-only, '\r\n', and mixed output on any platform.
    private static readonly char[] LineSeparators = ['\r', '\n'];

    // The groups must stay named: under RegexOptions.ExplicitCapture, unnamed groups do not
    // capture, so the "$1$2" references in Sanitize would emit literal text and silently break
    // redaction (see MA0023; regression history: 8c280d9e / 328291c5 / 0e79933a).
    // Add new known flags to the (?<flag>...) alternation below. Separators may be whitespace,
    // '=', or ':' (each optionally surrounded by whitespace). The value is a quoted string or
    // one or more non-whitespace characters, so single-character values and values beginning
    // with '-' are redacted too. The heuristic covers values after a known flag only.
    // Supply a redactor for centrally managed secret taxonomies.
    [GeneratedRegex(
        @"(?<flag>--password|--token|--api-key)(?<sep>\s*=\s*|\s*:\s*|\s+)(?:""[^""]*""|'[^']*'|\S+)",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, 3000)]
    private static partial Regex SensitiveArgPattern { get; }

    /// <summary>
    ///     Initialises a new instance of the <see cref="LoggingMiddleware"/> class.
    /// </summary>
    /// <param name="logger">
    ///     The logger used to write process invocation entry and exit information.
    ///     Resolved from the dependency injection container.
    /// </param>
    /// <param name="redactor">
    ///     An optional redactor applied to argument strings and captured stdout/stderr lines
    ///     before they are logged. When omitted, a built-in pattern redacts the values following
    ///     the <c>--password</c>, <c>--token</c>, and <c>--api-key</c> flags. Consumers can supply
    ///     Microsoft's <c>Microsoft.Extensions.Compliance.Redaction</c> redactor here to apply the
    ///     standard, centrally-maintained secret taxonomy instead of this heuristic.
    /// </param>
    public LoggingMiddleware(ILogger<LoggingMiddleware> logger, Func<string?, string>? redactor = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        
        _logger = logger;
        _redactor = redactor;
    }

    /// <summary>
    ///     Executes the middleware pipeline, logging process entry, exit, and failure details.
    /// </summary>
    /// <param name="context">The current invocation context.</param>
    /// <param name="next">The delegate to invoke the next middleware or the terminal pipeline.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task InvokeAsync(InvocationContext context, Func<InvocationContext, Task> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        // Execution passes a non-empty ArgumentList to the child and clears Arguments in that
        // case (see BaseProcessControlAdapter). Mirror that precedence so the log describes the
        // arguments passed to the process, and redaction uses the same string.
        string argumentsForLogging = context.Configuration.ArgumentList.Count > 0
            ? string.Join(" ", context.Configuration.ArgumentList)
            : context.Configuration.Arguments;

        string sanitizedArgs = Sanitize(argumentsForLogging);

        _logger.LogInformation("Invoking process {TargetFilePath} with arguments {Arguments}",
            context.Configuration.TargetFilePath,
            sanitizedArgs);

        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception,
                "Process {TargetFilePath} failed with an exception",
                context.Configuration.TargetFilePath);

            throw;
        }

        if (context.Result is null)
            return;

        _logger.LogInformation("Process {TargetFilePath} exited with code {ExitCode}",
            context.Configuration.TargetFilePath,
            context.Result.ExitCode);

        // Stdout/stderr Debug logging is only available for BufferedProcessResult,
        // where the output is captured as strings. For Raw mode the
        // streams are not read here — use BufferedProcessResult to see per-line logs.
        if (context.Result is BufferedProcessResult bufferedResult)
        {
            if (!string.IsNullOrEmpty(bufferedResult.StandardOutput))
            {
                foreach (string line in bufferedResult.StandardOutput.Split(
                             LineSeparators,
                             StringSplitOptions.RemoveEmptyEntries))
                {
                    _logger.LogDebug("STDOUT: {Line}", Sanitize(line));
                }
            }

            if (!string.IsNullOrEmpty(bufferedResult.StandardError))
            {
                foreach (string line in bufferedResult.StandardError.Split(
                             LineSeparators,
                             StringSplitOptions.RemoveEmptyEntries))
                {
                    _logger.LogDebug("STDERR: {Line}", Sanitize(line));
                }
            }
        }
    }

    /// <summary>
    ///     Redacts sensitive values from the supplied string before it is logged.
    /// </summary>
    /// <remarks>
    ///     When a custom <see cref="_redactor"/> was supplied it is applied to the whole value.
    ///     Otherwise, a built-in heuristic redacts the value following the <c>--password</c>,
    ///     <c>--token</c>, and <c>--api-key</c> flags. It matches whitespace, <c>=</c>, and
    ///     <c>:</c> separators, quoted values, and unquoted values of one character or more,
    ///     including values beginning with <c>-</c>.
    ///     <para>
    ///         Values with no recognised flag cannot be auto-redacted. Callers handling such
    ///         secrets should supply a redactor, for example Microsoft's
    ///         <c>Microsoft.Extensions.Compliance.Redaction</c>.
    ///     </para>
    /// </remarks>
    /// <param name="value">The raw string (argument string or captured output line).</param>
    /// <returns>The string with sensitive values replaced by <c>***</c>.</returns>
    private string Sanitize(string? value)
    {
        if (value is null)
            return string.Empty;

        if (_redactor is not null)
            return _redactor(value);

        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return SensitiveArgPattern.Replace(value, "$1$2***");
    }
}