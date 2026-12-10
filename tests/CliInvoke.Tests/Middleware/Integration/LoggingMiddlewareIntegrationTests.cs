/*
    CliInvoke.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using System.Linq;
using CliInvoke.Core.Middleware;
using CliInvoke.Extensions.Middleware.Logging;
using CliInvoke.Factories;

using Microsoft.Extensions.Logging;
using LoggingMiddleware = CliInvoke.Extensions.Middleware.Logging.LoggingMiddleware;

namespace CliInvoke.Tests.Middleware.Integration;

public class LoggingMiddlewareIntegrationTests
{
    private static (string FilePath, string Arguments) ResolveEchoCommand()
    {
        if (OperatingSystem.IsWindows())
            return ("cmd.exe", "/C echo Hello from CliInvoke");

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsMacOS() ||
            OperatingSystem.IsFreeBSD())
            return ("/bin/echo", "Hello from CliInvoke");

        throw new PlatformNotSupportedException("Unsupported OS for the echo integration test.");
    }

    [Test]
    public async Task UseLogging_CapturesEntryAndExitLogs_ForRealInvocation()
    {
        CapturingLogger<LoggingMiddleware> logger = new();

        ProcessMiddlewareBuilder builder = new(type =>
        {
            if (type == typeof(LoggingMiddleware))
                return new LoggingMiddleware(logger);

            throw new InvalidOperationException($"Unexpected type: {type.FullName}");
        });

        builder.UseLogging();
        IReadOnlyList<IProcessMiddleware> middlewares = builder.Build();
        ProcessInvoker invoker = new ProcessInvoker(new ExternalProcessFactory(), middlewares, null);

        (string filePath, string arguments) = ResolveEchoCommand();

        ProcessConfiguration config = new ProcessConfiguration(filePath, arguments);

        BufferedProcessResult result = await invoker.ExecuteBufferedAsync(
            config,
            ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        await Assert.That(result.ExitCode).IsEqualTo(0);

        // Entry and exit are logged at Information; stdout lines at Debug.
        bool hasEntryLog = logger.Entries.Any(e =>
            e.Level == LogLevel.Information && e.Message.Contains(filePath));
        bool hasExitLog = logger.Entries.Any(e =>
            e.Level == LogLevel.Information && e.Message.Contains("exited with code"));
        bool hasStdoutLog = logger.Entries.Any(e =>
            e.Level == LogLevel.Debug && e.Message.Contains("Hello from CliInvoke"));

        await Assert.That(hasEntryLog).IsTrue();
        await Assert.That(hasExitLog).IsTrue();
        await Assert.That(hasStdoutLog).IsTrue();
    }

    [Test]
    public async Task UseLogging_WithRedactor_AppliesSuppliedRedactor()
    {
        int callCount = 0;
        Func<string?, string> redactor = value =>
        {
            callCount++;
            return "REDACTED";
        };

        ProcessMiddlewareBuilder builder = new(_ =>
            throw new InvalidOperationException("The overload registers a middleware instance."));
        builder.UseLogging(redactor);

        IProcessMiddleware middleware = builder.Build().Single();
        InvocationContext context = new(
            new ProcessConfiguration("tool.exe", "--password hunter2"),
            ProcessExitConfiguration.CreateGraceful(),
            InvocationMode.Buffered);

        await middleware.InvokeAsync(context, _ => Task.CompletedTask).ConfigureAwait(true);

        await Assert.That(callCount).IsEqualTo(1);
    }

    [Test]
    public async Task InvokeAsync_SplitsLfOnlyStdoutIntoOneDebugLinePerLine()
    {
        CapturingLogger<LoggingMiddleware> logger = new();
        LoggingMiddleware middleware = new(logger);

        BufferedProcessResult bufferedResult = new(
            "tool.exe", 0, 1,
            "first\nsecond\nthird",
            string.Empty,
            DateTime.UtcNow, DateTime.UtcNow,
            canceled: false, signal: null, wasTruncated: false);

        InvocationContext context = new(
            new ProcessConfiguration("tool.exe", string.Empty),
            ProcessExitConfiguration.CreateGraceful(),
            InvocationMode.Buffered);

        await middleware.InvokeAsync(
            context,
            ctx =>
            {
                ctx.Result = bufferedResult;
                return Task.CompletedTask;
            }).ConfigureAwait(true);

        string[] stdoutLines = logger.Entries
            .Where(e => e.Level == LogLevel.Debug &&
                        e.Message.StartsWith("STDOUT: ", StringComparison.Ordinal))
            .Select(e => e.Message)
            .ToArray();

        await Assert.That(stdoutLines.Length).IsEqualTo(3);
        await Assert.That(stdoutLines[0]).IsEqualTo("STDOUT: first");
        await Assert.That(stdoutLines[1]).IsEqualTo("STDOUT: second");
        await Assert.That(stdoutLines[2]).IsEqualTo("STDOUT: third");
    }

    [Test]
    public async Task InvokeAsync_SplitsCrLfAndMixedStderrWithoutStrayCarriageReturns()
    {
        CapturingLogger<LoggingMiddleware> logger = new();
        LoggingMiddleware middleware = new(logger);

        BufferedProcessResult bufferedResult = new(
            "tool.exe", 0, 1,
            string.Empty,
            "alpha\r\nbeta\ngamma",
            DateTime.UtcNow, DateTime.UtcNow,
            canceled: false, signal: null, wasTruncated: false);

        InvocationContext context = new(
            new ProcessConfiguration("tool.exe", string.Empty),
            ProcessExitConfiguration.CreateGraceful(),
            InvocationMode.Buffered);

        await middleware.InvokeAsync(
            context,
            ctx =>
            {
                ctx.Result = bufferedResult;
                return Task.CompletedTask;
            }).ConfigureAwait(true);

        string[] stderrLines = logger.Entries
            .Where(e => e.Level == LogLevel.Debug &&
                        e.Message.StartsWith("STDERR: ", StringComparison.Ordinal))
            .Select(e => e.Message)
            .ToArray();

        await Assert.That(stderrLines.Length).IsEqualTo(3);
        await Assert.That(stderrLines[0]).IsEqualTo("STDERR: alpha");
        await Assert.That(stderrLines[1]).IsEqualTo("STDERR: beta");
        await Assert.That(stderrLines[2]).IsEqualTo("STDERR: gamma");
    }

    [Test]
    public async Task InvokeAsync_LogsFailureAndRethrows_WhenDownstreamThrows()
    {
        CapturingLogger<LoggingMiddleware> logger = new();
        LoggingMiddleware middleware = new(logger);

        InvocationContext context = new(
            new ProcessConfiguration("failing-tool.exe", string.Empty),
            ProcessExitConfiguration.CreateGraceful(),
            InvocationMode.Buffered);

        InvalidOperationException expected = new("downstream failed");

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await middleware.InvokeAsync(
                context,
                _ => Task.FromException(expected)).ConfigureAwait(true));

        await Assert.That(thrown).IsSameReferenceAs(expected);

        bool hasFailureLog = logger.Entries.Any(e =>
            e.Level == LogLevel.Error &&
            e.Message.Contains("failing-tool.exe") &&
            e.Message.Contains("failed with an exception"));
        bool hasExitLog = logger.Entries.Any(e => e.Message.Contains("exited with code"));

        await Assert.That(hasFailureLog).IsTrue();
        await Assert.That(hasExitLog).IsFalse();
    }
}
