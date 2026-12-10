/*
    CliInvoke.Extensions.Tests
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

using CliInvoke.Core.Middleware;
using CliInvoke.Extensions;
using CliInvoke.Extensions.Middleware.Truncation;
using Microsoft.Extensions.DependencyInjection;

namespace CliInvoke.Tests.Extensions.Middleware.Truncation;

/// <summary>
///     Tests for <see cref="OutputTruncationMiddleware"/> and the
///     <see cref="OutputTruncationMiddlewareExtensions.UseOutputTruncation(CliInvoke.Core.Middleware.IProcessMiddlewareBuilder)"/> registration extension.
/// </summary>
public class OutputTruncationMiddlewareTests
{
    private static InvocationContext CreateContext(MiddlewareItems items)
    {
        ProcessConfiguration config = new ProcessConfiguration("cmd.exe", "/C echo hi");
        InvocationContext ctx = new InvocationContext(config, ProcessExitConfiguration.CreateGraceful(), InvocationMode.Buffered,
            CancellationToken.None);
        ctx.Middleware = new MiddlewareContext(_ => Task.CompletedTask, CancellationToken.None, items);
        return ctx;
    }

    [Test]
    public async Task InvokeAsync_WritesDefaultCap_ToExitConfiguration()
    {
        MiddlewareItems items = new MiddlewareItems();
        InvocationContext ctx = CreateContext(items);
        OutputTruncationMiddleware middleware = new OutputTruncationMiddleware(TruncationOptions.Default);
        InvocationContext? downstream = null;

        await middleware.InvokeAsync(ctx, c =>
        {
            downstream = c;
            return Task.CompletedTask;
        }).ConfigureAwait(true);

        await Assert.That(downstream).IsNotNull();
        await Assert.That(downstream.ExitConfiguration.MaxBufferedOutputBytes).IsEqualTo(1_048_576);
    }

    [Test]
    public async Task TruncationOptions_Default_ReturnsIndependentInstances()
    {
        TruncationOptions first = TruncationOptions.Default;
        TruncationOptions second = TruncationOptions.Default;

        await Assert.That(ReferenceEquals(first, second)).IsFalse();
        await Assert.That(first.MaxBytes).IsEqualTo(1_048_576);
        await Assert.That(second.MaxBytes).IsEqualTo(1_048_576);
    }

    [Test]
    public async Task InvokeAsync_WritesConfiguredCap_ToExitConfiguration()
    {
        MiddlewareItems items = new MiddlewareItems();
        InvocationContext ctx = CreateContext(items);
        OutputTruncationMiddleware middleware = new OutputTruncationMiddleware(new TruncationOptions { MaxBytes = 2048 });
        InvocationContext? downstream = null;

        await middleware.InvokeAsync(ctx, c =>
        {
            downstream = c;
            return Task.CompletedTask;
        }).ConfigureAwait(true);

        await Assert.That(downstream).IsNotNull();
        await Assert.That(downstream.ExitConfiguration.MaxBufferedOutputBytes).IsEqualTo(2048);
    }

    [Test]
    public async Task InvokeAsync_InvokesNext()
    {
        MiddlewareItems items = new MiddlewareItems();
        InvocationContext ctx = CreateContext(items);
        OutputTruncationMiddleware middleware = new OutputTruncationMiddleware(TruncationOptions.Default);
        bool nextCalled = false;

        await middleware.InvokeAsync(ctx, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }).ConfigureAwait(true);

        await Assert.That(nextCalled).IsTrue();
    }

    [Test]
    public async Task UseOutputTruncation_RegistersMiddlewareInPipeline()
    {
        IServiceCollection services = new ServiceCollection();
        services.AddCliInvoke(builder => builder.UseOutputTruncation());
        IServiceProvider provider = services.BuildServiceProvider();

        using IServiceScope scope = provider.CreateScope();
        IProcessInvoker? invoker = scope.ServiceProvider.GetService<IProcessInvoker>();

        await Assert.That(invoker).IsNotNull();
        await Assert.That(invoker).IsTypeOf<ProcessInvoker>();
    }
}
