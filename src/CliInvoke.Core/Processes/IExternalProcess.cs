/*
    CliInvoke.Core

    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

namespace CliInvoke.Core.Processes;

/// <summary>
///     A contract for an external process that can be run.
/// </summary>
public interface IExternalProcess : IDisposable
{
    /// <summary>
    ///     Represents the configuration settings used by an external process.
    /// </summary>
    ProcessConfiguration Configuration { get; init; }

    /// <summary>
    ///     Represents the configuration for handling external process exit.
    /// </summary>
    ProcessExitConfiguration ExitConfiguration { get; }

    /// <summary>
    ///     Indicates whether the external process has exited.
    /// </summary>
    bool HasExited { get; }

    /// <summary>
    ///     Indicates whether the external process has started.
    /// </summary>
    bool HasStarted { get; }

    /// <summary>
    ///     Represents an event that occurs when the external process starts.
    /// </summary>
    /// <remarks>
    ///     An exception thrown by a subscriber terminates the already-started child before it
    ///     propagates out of <see cref="Start"/> or <see cref="StartAsync(CancellationToken)"/>,
    ///     so a failed subscription cannot orphan the process.
    /// </remarks>
    event EventHandler Started;

    /// <summary>
    ///     Represents an event that occurs when the external process exits.
    /// </summary>
    /// <remarks>
    ///     Exceptions thrown by subscribers are absorbed. The event is raised from a thread-pool
    ///     callback with no caller to observe the fault, and an escaping exception can terminate
    ///     the host.
    /// </remarks>
    event EventHandler Exited;

    /// <summary>
    ///     Synchronously starts the external process and returns its process ID.
    ///     Stdin piping is not performed by this method.
    /// </summary>
    /// <returns>The process ID of the started process.</returns>
    /// <exception cref="ObjectDisposedException">
    ///     Thrown when the instance has been disposed.
    /// </exception>
    int Start();

    /// <summary>
    ///     Asynchronously starts the external process, feeding the configured standard
    ///     input to the child when redirection is enabled.
    /// </summary>
    /// <param name="cancellationToken">
    ///     A cancellation token that can be used by other objects or threads
    ///     to receive notice of cancellation.
    /// </param>
    /// <returns>
    ///     A task that completes once the process has been launched and any configured
    ///     standard input has been piped to the child. The method does not wait for the
    ///     process to exit and produces no process result; obtain the result separately
    ///     via <see cref="WaitForExitOrTimeoutAsync(CancellationToken)"/> or
    ///     <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)"/>.
    /// </returns>
    /// <remarks>
    ///     Standard input is piped at most once per process. A later
    ///     <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)"/> call does
    ///     not pipe it again. Calling <see cref="Start"/> instead leaves the copy to that
    ///     capture method.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">
    ///     Thrown when the instance has been disposed.
    /// </exception>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>
    ///     Starts the external process asynchronously using the specified configuration,
    ///     feeding that configuration's standard input to the child.
    /// </summary>
    /// <param name="configuration">The configuration settings for starting the external process.</param>
    /// <param name="cancellationToken">
    ///     A cancellation token that can be used by other objects or threads
    ///     to receive notice of cancellation.
    /// </param>
    /// <returns>
    ///     A task that completes once the process has been launched and the supplied
    ///     configuration's standard input has been piped to the child. The method does
    ///     not wait for the process to exit and produces no process result; obtain the
    ///     result separately via <see cref="WaitForExitOrTimeoutAsync(CancellationToken)"/>
    ///     or <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)"/>.
    /// </returns>
    /// <remarks>
    ///     Standard input is piped at most once per process. A later
    ///     <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)"/> call does
    ///     not pipe it again. Calling <see cref="Start"/> instead leaves the copy to that
    ///     capture method.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">
    ///     Thrown when the instance has been disposed.
    /// </exception>
    Task StartAsync(ProcessConfiguration configuration, CancellationToken cancellationToken);

    /// <summary>
    ///     Asynchronously waits for the process to exit or a specified timeout period to elapse.
    /// </summary>
    /// <remarks>
    ///     This method does not drain redirected output. When
    ///     <see cref="Configuration"/> has <see cref="ProcessConfiguration.OutputRedirection"/>
    ///     enabled and the child writes more than the operating-system pipe buffer, the
    ///     child blocks on the full pipe and the wait never completes (the raw-mode pipe
    ///     deadlock). The invocation pipelines (<c>CliRun</c>, <c>IProcessInvoker</c>)
    ///     normalize Raw-mode invocations by forcing redirection off before the process
    ///     starts; direct <see cref="IExternalProcess"/> users bypass that pipeline, so
    ///     either disable output redirection or use
    ///     <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)"/> to
    ///     capture (and thereby drain) the redirected streams.
    /// </remarks>
    /// <param name="cancellationToken">
    ///     A cancellation token that can be used by other objects or threads
    ///     to receive notice of cancellation.
    /// </param>
    /// <returns>
    ///     A task that represents the asynchronous operation.
    ///     The result is a plain <see cref="ProcessResult" /> containing the child process's
    ///     exit details; it does <b>not</b> include buffered standard output or standard
    ///     error text. To capture buffered output, use
    ///     <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)" /> instead.
    /// </returns>
    Task<ProcessResult> WaitForExitOrTimeoutAsync(CancellationToken cancellationToken);
    
    /// <summary>
    ///     Asynchronously feeds the configured standard input to the child when redirection
    ///     is enabled and no start method already piped it, captures output, and waits for
    ///     the external process to exit or a specified timeout period to elapse.
    /// </summary>
    /// <remarks>
    ///     Standard input is piped at most once per process. When a
    ///     <see cref="StartAsync(CancellationToken)"/> overload already piped it, this method
    ///     skips the copy. <see cref="Start"/> does not pipe, so this method pipes after it.
    /// </remarks>
    /// <param name="cancellationToken">
    ///     A cancellation token that can be used by other objects or threads
    ///     to receive notice of cancellation.
    /// </param>
    /// <param name="maxStandardOutputBytes">
    ///     An optional maximum number of bytes to capture from standard output before truncating.
    ///     <c>null</c> means no cap is applied.
    /// </param>
    /// <param name="maxStandardErrorBytes">
    ///     An optional maximum number of bytes to capture from standard error before truncating.
    ///     <c>null</c> means no cap is applied.
    /// </param>
    /// <returns>
    ///     A task that represents the asynchronous operation. The result contains the buffered
    ///     process result when the method completes. When cancellation occurs and
    ///     <see cref="ProcessExitConfiguration.CancellationThrowsException"/> is
    ///     <see langword="false"/> (the default), the method returns a normal
    ///     <see cref="BufferedProcessResult"/> with <c>Canceled</c> set to
    ///     <see langword="true"/> and the output that completed before cancellation,
    ///     instead of throwing. When the output drain itself was cancelled, the captured
    ///     output is empty. An <see cref="OperationCanceledException"/> is thrown only
    ///     when <see cref="ProcessExitConfiguration.CancellationThrowsException"/> is
    ///     <see langword="true"/> or when a genuine stream failure occurs.
    /// </returns>
    Task<BufferedProcessResult> CaptureBufferedResultAsync(
        CancellationToken cancellationToken,
        long? maxStandardOutputBytes = null,
        long? maxStandardErrorBytes = null);

    /// <summary>
    ///     Requests forceful termination of the associated external process and returns promptly
    ///     without waiting for the child to exit. Callers that need to observe termination should
    ///     use <see cref="WaitForExitOrTimeoutAsync(CancellationToken)"/> or
    ///     <see cref="CaptureBufferedResultAsync(CancellationToken, long?, long?)"/>.
    /// </summary>
    /// <exception cref="ObjectDisposedException">
    ///     Thrown when the instance has been disposed.
    /// </exception>
    Task Kill();
}