/*
    CliInvoke.Extensions.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Core.Exceptions;
using CliInvoke.Core.Factories;
using CliInvoke.Core.Middleware;
using CliInvoke.Core.Processes;
using CliInvoke.Extensions;
using CliInvoke.Extensions.Middleware.Retry;
using Microsoft.Extensions.DependencyInjection;

namespace CliInvoke.Tests.Extensions.Middleware.Retry;

/// <summary>
///     Tests for <see cref="RetryMiddleware"/> and the <c>UseRetryPolicy</c> registration extension.
/// </summary>
public class RetryMiddlewareTests
{
    private static InvocationContext CreateContext(CancellationToken cancellationToken = default)
    {
        ProcessConfiguration config = new ProcessConfiguration("cmd.exe", "/C echo hi");
        return new InvocationContext(config, ProcessExitConfiguration.CreateGraceful(), InvocationMode.Buffered,
            cancellationToken);
    }

    private static IRetryClassifier AlwaysRetry()
        => new AlwaysRetryClassifier();

    private static IRetryClassifier NeverRetry()
        => new NeverRetryClassifier();

    private static ProcessResult MakeResult()
        => new("dummy", 1, 1, DateTime.UtcNow, DateTime.UtcNow, false, null);

    [Test]
    public async Task InvokeAsync_RetriesUntilMaxAttempts_WhenAlwaysRetryable()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 3,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            Strategy = RetryBackoffStrategy.Fixed,
        };
        RetryMiddleware middleware = new RetryMiddleware(AlwaysRetry(), options);
        InvocationContext ctx = CreateContext();

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Result = MakeResult();
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(3);
    }

    [Test]
    public async Task InvokeAsync_DoesNotRetry_WhenNotRetryable()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 3,
            BaseDelay = TimeSpan.FromMilliseconds(1),
        };
        RetryMiddleware middleware = new RetryMiddleware(NeverRetry(), options);
        InvocationContext ctx = CreateContext();

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Result = MakeResult();
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(1);
    }

    [Test]
    public async Task InvokeAsync_StopsWhenResultIsNull()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 3,
            BaseDelay = TimeSpan.FromMilliseconds(1),
        };
        RetryMiddleware middleware = new RetryMiddleware(AlwaysRetry(), options);
        InvocationContext ctx = CreateContext();

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Result = null;
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(1);
    }

    [Test]
    public async Task InvokeAsync_DoesNotRetry_WhenExitCodeZero()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 3,
            BaseDelay = TimeSpan.FromMilliseconds(1),
        };
        RetryMiddleware middleware = new RetryMiddleware(RetryConditions.NonZeroExitCode(), options);
        InvocationContext ctx = CreateContext();

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Result = new ProcessResult("dummy", 0, 1, DateTime.UtcNow, DateTime.UtcNow, false, null);
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(1);
    }

    [Test]
    public async Task Constructor_Throws_WhenMaxAttemptsIsLessThanOne()
    {
        RetryOptions options = new RetryOptions { MaxAttempts = 0 };

        await Assert.That(() => new RetryMiddleware(AlwaysRetry(), options))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task Constructor_Throws_WhenBaseDelayIsNegative()
    {
        RetryOptions options = new RetryOptions { BaseDelay = TimeSpan.FromMilliseconds(-1) };

        await Assert.That(() => new RetryMiddleware(AlwaysRetry(), options))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task InvokeAsync_PerformsExactlyOneAttempt_WhenMaxAttemptsIsOne()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 1,
            BaseDelay = TimeSpan.FromMilliseconds(1),
        };
        RetryMiddleware middleware = new RetryMiddleware(AlwaysRetry(), options);
        InvocationContext ctx = CreateContext();

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Result = MakeResult();
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(1);
    }

    [Test]
    public async Task InvokeAsync_BackoffCancellation_ThrowsNormalizedCliInvokeCanceledException()
    {
        using CancellationTokenSource cts = new();
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 3,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            Strategy = RetryBackoffStrategy.Fixed,
        };
        RetryMiddleware middleware = new RetryMiddleware(AlwaysRetry(), options);
        InvocationContext ctx = CreateContext(cts.Token);

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Result = MakeResult();
            cts.Cancel();
            return Task.CompletedTask;
        };

        CliInvokeCanceledException? thrown = null;
        try
        {
            await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);
        }
        catch (CliInvokeCanceledException exception)
        {
            thrown = exception;
        }

        // A cancellation raised by the backoff wait is normalized like process cancellation, keeps
        // the original exception and token, and does not lead to another attempt.
        await Assert.That(thrown).IsNotNull();
        await Assert.That(thrown!.InnerException is OperationCanceledException).IsTrue();
        await Assert.That(thrown.CancellationToken).IsEqualTo(cts.Token);
        await Assert.That(attempts).IsEqualTo(1);
    }

    [Test]
    public async Task InvokeAsync_DownstreamSkipsResultOnRetry_LeavesPreviousResultInPlace()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 2,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            Strategy = RetryBackoffStrategy.Fixed,
        };
        RetryMiddleware middleware = new RetryMiddleware(AlwaysRetry(), options);
        InvocationContext ctx = CreateContext();
        ProcessResult firstResult = MakeResult();

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            if (attempts == 1)
                c.Result = firstResult;

            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(ReferenceEquals(ctx.Result, firstResult)).IsTrue();
    }

    [Test]
    public async Task InvokeAsync_MiddlewareItems_PersistAcrossAttempts()
    {
        RetryOptions options = new RetryOptions
        {
            MaxAttempts = 2,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            Strategy = RetryBackoffStrategy.Fixed,
        };
        RetryMiddleware middleware = new RetryMiddleware(AlwaysRetry(), options);
        InvocationContext ctx = CreateContext();
        ctx.Middleware = new MiddlewareContext(_ => Task.CompletedTask, CancellationToken.None);

        int attempts = 0;
        Func<InvocationContext, Task> next = c =>
        {
            attempts++;
            c.Middleware!.Items.Set("attempts", attempts);
            c.Result = MakeResult();
            return Task.CompletedTask;
        };

        await middleware.InvokeAsync(ctx, next).ConfigureAwait(true);

        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(ctx.Middleware!.Items.Get<int>("attempts")).IsEqualTo(2);
    }

    [Test]
    public async Task Default_ReturnsFreshInstanceWithDocumentedDefaults()
    {
        RetryOptions first = RetryOptions.Default;
        RetryOptions second = RetryOptions.Default;

        await Assert.That(ReferenceEquals(first, second)).IsFalse();
        await Assert.That(first.MaxAttempts).IsEqualTo(3);
        await Assert.That(first.BaseDelay).IsEqualTo(TimeSpan.FromMilliseconds(100));
        await Assert.That(first.Strategy).IsEqualTo(RetryBackoffStrategy.Exponential);
    }

    [Test]
    public async Task UseRetryPolicy_RegistersConfiguredInvoker()
    {
        IServiceCollection services = new ServiceCollection();
        // Register UseRetryPolicy() first, then replace the retry classifier and process factory with stubs.
        // Registering after AddCliInvoke ensures our singleton registrations win over the ones it adds.
        services.AddCliInvoke(builder => builder.UseRetryPolicy());

        // A retry classifier that always classifies the result as retryable, plus a stub process factory that
        // avoids spawning real processes. Executing through the resolved IProcessInvoker (not a
        // manually-built ProcessInvoker) proves the registration actually adds the middleware: if
        // UseRetryPolicy() stopped registering it, the stub would run once and the retry count would
        // not reach MaxAttempts.
        CountingRetryClassifier policy = new CountingRetryClassifier();
        StubExternalProcessFactory factory = new StubExternalProcessFactory();
        services.AddSingleton<IRetryClassifier>(policy);
        services.AddSingleton<IExternalProcessFactory>(factory);

        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        // Preserve the original service-resolution assertions.
        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();

        // The retry middleware is registered and active: the retryable result is attempted
        // MaxAttempts times rather than once, and the classifier is consulted once per attempt.
        ProcessConfiguration config = new ProcessConfiguration("cmd.exe", "/C echo hi");
        await invoker.ExecuteBufferedAsync(config, ProcessExitConfiguration.CreateGraceful()).ConfigureAwait(true);

        await Assert.That(policy.Calls).IsEqualTo(RetryOptions.Default.MaxAttempts);
    }

    [Test]
    public async Task ComputeDelay_Linear_GrowsByBaseDelayPerAttempt()
    {
        RetryOptions options = new RetryOptions
        {
            BaseDelay = TimeSpan.FromMilliseconds(10),
            Strategy = RetryBackoffStrategy.Linear,
        };

        await Assert.That(RetryMiddleware.ComputeDelay(1, options).Ticks)
            .IsEqualTo(TimeSpan.FromMilliseconds(10).Ticks);
        await Assert.That(RetryMiddleware.ComputeDelay(2, options).Ticks)
            .IsEqualTo(TimeSpan.FromMilliseconds(20).Ticks);
        await Assert.That(RetryMiddleware.ComputeDelay(3, options).Ticks)
            .IsEqualTo(TimeSpan.FromMilliseconds(30).Ticks);
    }

    [Test]
    public async Task ComputeDelay_Exponential_GrowsByPowerOfTwo_ForValidSettings()
    {
        RetryOptions options = new RetryOptions
        {
            BaseDelay = TimeSpan.FromMilliseconds(10),
            Strategy = RetryBackoffStrategy.Exponential,
        };

        await Assert.That(RetryMiddleware.ComputeDelay(1, options).Ticks)
            .IsEqualTo(TimeSpan.FromMilliseconds(10).Ticks);
        await Assert.That(RetryMiddleware.ComputeDelay(2, options).Ticks)
            .IsEqualTo(TimeSpan.FromMilliseconds(20).Ticks);
        await Assert.That(RetryMiddleware.ComputeDelay(3, options).Ticks)
            .IsEqualTo(TimeSpan.FromMilliseconds(40).Ticks);
    }

    [Test]
    public async Task ComputeDelay_ClampsToTaskDelayMax_ForExponentialOverflow()
    {
        // base at the Task.Delay maximum: attempt 2 doubles it, which exceeds the limit, so it must be clamped.
        TimeSpan maxDelay = TimeSpan.FromMilliseconds(int.MaxValue);
        RetryOptions options = new RetryOptions
        {
            BaseDelay = maxDelay,
            Strategy = RetryBackoffStrategy.Exponential,
            MaxAttempts = 3,
        };

        await Assert.That(RetryMiddleware.ComputeDelay(1, options).Ticks).IsEqualTo(maxDelay.Ticks);
        await Assert.That(RetryMiddleware.ComputeDelay(2, options).Ticks).IsEqualTo(maxDelay.Ticks);
    }

    [Test]
    public async Task ComputeDelay_Exponential_LargeBaseDelay_ClampsToMaxTaskDelay()
    {
        TimeSpan maxDelay = TimeSpan.FromMilliseconds(int.MaxValue);
        RetryOptions options = new RetryOptions
        {
            BaseDelay = maxDelay,
            Strategy = RetryBackoffStrategy.Exponential,
            MaxAttempts = 50,
        };

        TimeSpan delay = RetryMiddleware.ComputeDelay(2, options);

        await Assert.That(delay.Ticks).IsEqualTo(maxDelay.Ticks);
        await Assert.That(delay.Ticks).IsGreaterThanOrEqualTo(0);
    }

    [Test]
    public async Task ComputeDelay_Linear_LargeAttemptCount_ClampsToMaxTaskDelay()
    {
        TimeSpan maxDelay = TimeSpan.FromMilliseconds(int.MaxValue);
        RetryOptions options = new RetryOptions
        {
            BaseDelay = maxDelay,
            Strategy = RetryBackoffStrategy.Linear,
            MaxAttempts = 50,
        };

        TimeSpan delay = RetryMiddleware.ComputeDelay(2, options);

        await Assert.That(delay.Ticks).IsEqualTo(maxDelay.Ticks);
        await Assert.That(delay.Ticks).IsGreaterThanOrEqualTo(0);
    }

    [Test]
    public async Task ComputeDelay_Exponential_HugeAttemptCount_ClampsToMaxTaskDelay()
    {
        TimeSpan maxDelay = TimeSpan.FromMilliseconds(int.MaxValue);
        RetryOptions options = new RetryOptions
        {
            BaseDelay = TimeSpan.FromMilliseconds(100),
            Strategy = RetryBackoffStrategy.Exponential,
            MaxAttempts = 1000,
        };

        TimeSpan delay = RetryMiddleware.ComputeDelay(50, options);

        await Assert.That(delay.Ticks).IsEqualTo(maxDelay.Ticks);
        await Assert.That(delay.Ticks).IsGreaterThanOrEqualTo(0);
    }

    [Test]
    public async Task ComputeDelay_CombinedLargeBaseDelayAndAttemptCount_AlwaysNonNegative()
    {
        TimeSpan maxDelay = TimeSpan.FromMilliseconds(int.MaxValue);
        RetryOptions options = new RetryOptions
        {
            BaseDelay = TimeSpan.FromMilliseconds(1000),
            Strategy = RetryBackoffStrategy.Exponential,
            MaxAttempts = int.MaxValue / 2,
        };

        for (int attempt = 1; attempt <= 10; attempt++)
        {
            TimeSpan delay = RetryMiddleware.ComputeDelay(attempt, options);

            await Assert.That(delay.Ticks).IsGreaterThanOrEqualTo(0);
            await Assert.That(delay.Ticks).IsLessThanOrEqualTo(maxDelay.Ticks);
        }
    }

    /// <summary>
    ///     A retry classifier that always returns <c>true</c> (retry).
    /// </summary>
    private sealed class AlwaysRetryClassifier : IRetryClassifier
    {
        public bool ShouldRetry(ProcessResult result) => true;
    }

    /// <summary>
    ///     A retry classifier that always returns <c>false</c> (no retry).
    /// </summary>
    private sealed class NeverRetryClassifier : IRetryClassifier
    {
        public bool ShouldRetry(ProcessResult result) => false;
    }

    /// <summary>
    ///     A retry classifier that always returns <c>true</c> and records how many times it is consulted.
    /// </summary>
    private sealed class CountingRetryClassifier : IRetryClassifier
    {
        public int Calls;

        public bool ShouldRetry(ProcessResult result)
        {
            Calls++;
            return true;
        }
    }

    /// <summary>
    ///     A factory returning a <see cref="StubExternalProcess"/> so retry behaviour can be exercised
    ///     without starting a real process.
    /// </summary>
    private sealed class StubExternalProcessFactory : IExternalProcessFactory
    {
        public IExternalProcess CreateExternalProcess(ProcessConfiguration configuration)
            => new StubExternalProcess(configuration);

        public IExternalProcess CreateExternalProcess(
            ProcessConfiguration configuration,
            ProcessExitConfiguration exitConfiguration)
            => new StubExternalProcess(configuration, exitConfiguration);
    }

    /// <summary>
    ///     A no-op <see cref="IExternalProcess"/> that returns sentinel results, used to drive the retry loop.
    /// </summary>
    private sealed class StubExternalProcess : IExternalProcess
    {
        public StubExternalProcess(ProcessConfiguration configuration)
            : this(configuration, ProcessExitConfiguration.CreateGraceful())
        {
        }

        public StubExternalProcess(ProcessConfiguration configuration, ProcessExitConfiguration exitConfiguration)
        {
            Configuration = configuration;
            ExitConfiguration = exitConfiguration;
        }

        public ProcessConfiguration Configuration { get; init; }

        public ProcessExitConfiguration ExitConfiguration { get; }

        public bool HasExited => true;

        public bool HasStarted { get; private set; }

        public event EventHandler? Started;

        public event EventHandler? Exited;

        public int Start()
        {
            HasStarted = true;
            Started?.Invoke(this, EventArgs.Empty);
            return 0;
        }

        public Task StartAsync(CancellationToken cancellationToken)
            => StartAsync(Configuration, cancellationToken);

        public Task StartAsync(ProcessConfiguration configuration, CancellationToken cancellationToken)
        {
            HasStarted = true;
            Started?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task<ProcessResult> WaitForExitOrTimeoutAsync(CancellationToken cancellationToken)
        {
            DateTime now = DateTime.UtcNow;
            return Task.FromResult(new ProcessResult(
                Configuration.TargetFilePath, 0, 0, now, now, false, null));
        }

        public Task<BufferedProcessResult> CaptureBufferedResultAsync(
            CancellationToken cancellationToken,
            long? maxStandardOutputBytes = null,
            long? maxStandardErrorBytes = null)
        {
            DateTime now = DateTime.UtcNow;
            return Task.FromResult(new BufferedProcessResult(
                Configuration.TargetFilePath, 0, 0, string.Empty, string.Empty,
                now, now, false, null));
        }

        public Task Kill() => Task.CompletedTask;

        public void Dispose()
        {
        }
    }
}
