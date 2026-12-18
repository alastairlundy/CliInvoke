/*
    CliInvoke
    Copyright (C) 2024-2026  Alastair Lundy

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
   */

using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

using Microsoft.Win32.SafeHandles;

using CliInvoke.Processes.Internal.Cancellation;
using CliInvoke.Processes.Internal.ControlAdapters;
// ReSharper disable ConditionalAccessQualifierIsNonNullableAccordingToAPIContract

namespace CliInvoke.Processes.Internal;

internal class ProcessWrapper : Process
{
    /// <summary>
    /// Computes how long, in seconds, the graceful cancellation path should wait after the
    /// interrupt signal has been sent before giving up and falling back to
    /// (optionally) a forceful exit.
    /// </summary>
    /// <param name="timeoutSeconds">The user-supplied timeout threshold, in whole seconds.</param>
    /// <returns>
    /// <c>min(10 + floor(timeoutSeconds * 0.05), 20)</c>, i.e. a fixed 10s base plus 5% of the
    /// requested timeout (rounded down to an integer), capped at 20s.
    /// </returns>
    internal static int CalculatePostInterruptGracePeriodSeconds(int timeoutSeconds)
    {
        int waitSeconds = 10 + (int)Math.Floor(timeoutSeconds * 0.05);
        return Math.Min(waitSeconds, 20);
    }

    /// <summary>
    /// Computes the total maximum time, in seconds, that a graceful cancellation may take.
    /// This includes the initial timeout before the interrupt is sent, plus the grace period
    /// after the interrupt.
    /// </summary>
    /// <param name="timeoutSeconds">The user-supplied timeout threshold, in whole seconds.</param>
    /// <returns>
    /// <c>timeoutSeconds + CalculatePostInterruptGracePeriodSeconds(timeoutSeconds)</c>.
    /// </returns>
    internal static int CalculateGracefulTimeoutWaitSeconds(int timeoutSeconds) 
        => timeoutSeconds + CalculatePostInterruptGracePeriodSeconds(timeoutSeconds);

    // Synchronisation primitive to prevent simultaneous cancellation attempts
    private readonly SemaphoreSlim _cancellationSemaphore = new(1, 1);

    // Guards ExitTime: written once by the Exited event callback (OnExited) or, when that
    // callback has not run yet, by the wait paths' fallback (EnsureExitTime). Single-assignment
    // under this lock keeps readers from ever observing default(DateTime) or a torn value.
    private readonly Lock _exitTimeSync = new();

    // Resolved cancellation reason, persisted across the wait so Cancelled can be computed afterward.
    private CancellationReason _cancellationReason = CancellationReason.NotKnown;

#if NET11_0
    // True while a process created suspended via ProcessStartInfo.StartSuspended
    // (net11.0 leg, Windows/macOS only — set in Start()) is still awaiting its initial
    // release. This is a one-shot: ResumeProcess consumes it when it delivers the
    // creation-suspended release through SafeProcessHandle.Resume(); every resume after
    // that takes the per-OS control-adapter route, which resumes all threads and keeps
    // the public Suspend/Resume pair symmetric. Also tells OnStarted that no post-start
    // suspend step is needed.
    private bool _awaitingInitialResume;

    // Guards DisposeStandardHandles against repeated StartInfo access after disposal.
    private bool _standardHandlesDisposed;

    private readonly bool _nullStandardHandles;
#endif

    internal ProcessWrapper(ProcessConfiguration configuration,
        FileInfo resolvedFilePath)
    {
        ProcessControlAdapter = ProcessControlAdapterFactory.Create();
        ResourcePolicy = configuration.ResourcePolicy;
#if NET11_0
        _nullStandardHandles = configuration.NullStandardHandles;
#endif

        ProcessControlAdapter.ApplyConfiguration(this, configuration);
        StartInfo.FileName = resolvedFilePath.FullName;

        // Validated here rather than in ApplyConfiguration: the resolved absolute path can be
        // substantially longer than the unresolved TargetFilePath (PATH lookup / recursion),
        // so measuring before this overwrite would under-count the real command line.
        if (OperatingSystem.IsWindows())
            BaseProcessControlAdapter.ValidateCommandLineLength(StartInfo);

        ProcessName = StartInfo.FileName;
        EnableRaisingEvents = true;
        Exited += OnExited;
        Started += OnStarted;

        HasStarted = false;
    }

#if NET11_0
    /// <summary>
    ///     Releases the explicit standard handles carried by <see cref="Process.StartInfo" />,
    ///     if present. <see cref="Start" /> calls this after the child starts, and
    ///     <see cref="Dispose(bool)" /> calls it on disposal. Later calls return without
    ///     effect, because <see cref="SafeHandle.Dispose" /> tolerates repeats.
    ///     <see cref="OpenNullStandardHandles" /> clears the guard when it opens
    ///     the three handles again.
    /// </summary>
    internal void DisposeStandardHandles()
    {
        if (_standardHandlesDisposed)
            return;

        _standardHandlesDisposed = true;
        StartInfo.StandardInputHandle?.Dispose();
        StartInfo.StandardOutputHandle?.Dispose();
        StartInfo.StandardErrorHandle?.Dispose();
    }

    /// <summary>
    ///     Opens the three null-device handles into <see cref="Process.StartInfo" />.
    ///     If opening a later handle fails, the catch block releases the handles
    ///     already opened.
    /// </summary>
    internal void OpenNullStandardHandles()
    {
        _standardHandlesDisposed = false;

        SafeFileHandle? nullInputHandle = null;
        SafeFileHandle? nullOutputHandle = null;
        SafeFileHandle? nullErrorHandle = null;

        try
        {
            nullInputHandle = File.OpenNullHandle();
            StartInfo.StandardInputHandle = nullInputHandle;
            nullOutputHandle = File.OpenNullHandle();
            StartInfo.StandardOutputHandle = nullOutputHandle;
            nullErrorHandle = File.OpenNullHandle();
            StartInfo.StandardErrorHandle = nullErrorHandle;
        }
        catch
        {
            nullInputHandle?.Dispose();
            nullOutputHandle?.Dispose();
            nullErrorHandle?.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Releases any explicit standard handles carried by
    ///     <see cref="Process.StartInfo" /> when the wrapper is disposed. The child received
    ///     duplicated copies at start, so closing the parent's handles here never affects a
    ///     running child.
    /// </summary>
    /// <param name="disposing">
    ///     <see langword="true" /> when called from <see cref="IDisposable.Dispose" />;
    ///     <see langword="false" /> from the finalizer path.
    /// </param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            DisposeStandardHandles();

        base.Dispose(disposing);
    }
#endif
    
    internal BaseProcessControlAdapter ProcessControlAdapter { get; }

    internal ProcessResourcePolicy ResourcePolicy { get; }

    internal bool HasStarted { get; private set; }

    internal new DateTime StartTime { get; private set; }

    internal new DateTime ExitTime { get; private set; }

    internal new int Id { get; private set; }

    // ReSharper disable once UnusedAutoPropertyAccessor.Global
    internal new string ProcessName { get; private set; }

    /// <summary>
    ///     A value indicating whether the library terminated the process via its cancellation
    ///     machinery (timeout or requested cancellation) rather than the process exiting on its own.
    /// </summary>
    internal bool Canceled =>
        _cancellationReason is CancellationReason.Timeout or CancellationReason.RequestedCancellation;

    // The child's stdin writer, cached during Start() for the same reason as the
    // StandardOutput/StandardError readers below: property access throws post-exit on
    // .NET 10 for fast-exiting processes. Closed by PipeStandardInputAsync to deliver
    // EOF to stdin-reading children.
    private StreamWriter? _cachedStdInWriter;

    /// <summary>
    ///     The POSIX signal that terminated the process (Unix only), obtained via the control adapter.
    /// </summary>
    /// <remarks>
    ///     On the net11.0 leg this reads the runtime's exit-status introspection
    ///     (<c>TryWaitForExitStatus</c>) instead of the adapter's 128+n exit-code heuristic.
    ///     The runtime casts the raw positive native signal number (<c>WTERMSIG</c>) into
    ///     <see cref="PosixSignal"/>, so before any check, positive raw values are converted
    ///     through the adapter's platform-specific signal-number mapping; the SIGKILL→null
    ///     and unknown-signal→null contracts are preserved so both legs report identical
    ///     <see cref="ProcessResult"/> values.
    /// </remarks>
    // On net11.0 the base Process type gains a Signal(PosixSignal) method; this
    // terminating-signal property intentionally keeps its name, so the hide
    // warning is suppressed (the net10.0 base has no Signal member at all).
#pragma warning disable CS0108
    internal PosixSignal? Signal
#pragma warning restore CS0108
    {
        get
        {
#if NET11_0
            // TimeSpan.Zero makes this a non-blocking status check. Not-yet-exited (or
            // un-started) falls through to the adapter path below, which reads ExitCode
            // and throws InvalidOperationException exactly like the net10.0 leg.
            bool hasStatus;
#pragma warning disable CA1416 // TryWaitForExitStatus is marked ios/tvos-unsupported; this internal property is only reached from ios/tvos-annotated wait paths.
            hasStatus = TryWaitForExitStatus(TimeSpan.Zero, out ProcessExitStatus? exitStatus);
#pragma warning restore CA1416
            if (hasStatus && exitStatus is not null)
            {
                PosixSignal? signal = exitStatus.Signal;

                // The runtime casts the raw positive WTERMSIG into PosixSignal, but BCL members
                // are negative sentinels (SIGTERM = -4), so a raw positive value can never equal
                // a member. Map it through the adapter (Linux vs BSD numbering) BEFORE the
                // SIGKILL/undefined checks below; negative values pass through untouched.
                if (signal is not null && (int)signal.Value > 0)
                {
                    signal = ProcessControlAdapter.MapNativeSignalNumber((int)signal.Value);
                }

                // Parity with the net10.0 heuristic: SIGKILL and undefined values both map to
                // null (see the property remarks).
#pragma warning disable CA1416 // PosixSignal members are unix-flavoured; Signal is always null on Windows so this comparison never fires there.
                if (signal is PosixSignal.SIGKILL)
                    return null;
#pragma warning restore CA1416

                if (signal is not null && !Enum.IsDefined(signal.Value))
                    return null;

                return signal;
            }

            return ProcessControlAdapter.GetTerminatingSignal(ExitCode);
#else
            return ProcessControlAdapter.GetTerminatingSignal(ExitCode);
#endif
        }
    }
    
    private void OnStarted(object? sender, EventArgs e)
    {
            // Already exited before this handler runs; no thread has been suspended yet.
            if (HasExited) return;

#if NET11_0
            // net11.0 Windows/macOS start creation-suspended; Linux/FreeBSD and shell starts
            // keep the legacy suspend/apply/resume cycle.
            if (!_awaitingInitialResume)
#endif
            {
                try
                {
                    SuspendProcess();
                }
                catch (InvalidOperationException)
                {
                    // Fall through: a partial freeze must still reach the resume in the finally.
                }
                catch (Win32Exception exception) when (IsErrnoNoSuchProcess(exception))
                {
                    // ESRCH: no signal delivered, but still fall through for the same reason.
                }
            }

            // Capture live-child resume failures here; throwing from the finally would mask an
            // in-flight SetResourcePolicy exception (MA0072).
            Exception? resumeFailure = null;

            // Only the exception types a resume can actually raise enter the exit-race and
            // forceful-kill handling below: OS-level delivery failures (Win32Exception, from
            // ResumeThread/kill/SafeHandle.Resume) and Process state failures
            // (InvalidOperationException, which also covers the derived ObjectDisposedException
            // from a released handle). Any other exception type is a defect in the resume path,
            // not a failed resume, and must propagate unchanged instead of triggering a kill.
            void HandleResumeFailure(Exception exception)
            {
                if (IsFullyTerminated())
                {
                    // Handle signaled: no threads remain, so a failed resume is benign.
                    return;
                }

                // Live child or pre-signal window: kill it so it cannot stay suspended.
                try
                {
                    ForcefulExit(skipExitedGuard: true);
                }
                catch (Exception)
                {
                    // Best-effort kill.
                }

                // Surface only genuine live-child failures.
                if (!IsProcessGone())
                    resumeFailure = exception;
            }

            try
            {
                ProcessControlAdapter.SetResourcePolicy(this, ResourcePolicy);
            }
            catch (InvalidOperationException)
            {
                // Process exited before we could set the resource policy.
            }
            catch (Win32Exception exception) when (IsErrnoNoSuchProcess(exception))
            {
                // Setters raise ESRCH for an already-reaped child; unrelated failures surface.
            }
            finally
            {
                // Resume even when HasExited is true: on Windows it becomes true before the handle
                // signals, while threads may still be frozen mid-termination.
                try
                {
                    ResumeProcess(skipExitedGuard: true);
                }
                catch (Win32Exception exception) when (IsErrnoNoSuchProcess(exception))
                {
                    // ESRCH: nothing left to resume.
                }
                catch (InvalidOperationException exception)
                {
                    HandleResumeFailure(exception);
                }
                catch (Win32Exception exception)
                {
                    HandleResumeFailure(exception);
                }
            }

            // Safe to surface the resume failure now.
            if (resumeFailure is not null)
                throw resumeFailure;
    }

    /// <summary>
    ///     Matches Linux, macOS, and FreeBSD <c>Win32Exception</c> translations of
    ///     errno <c>ESRCH</c> (3), which mean the child process is gone. Windows maps
    ///     its own error numbers into the same exception type (3 is
    ///     <c>ERROR_PATH_NOT_FOUND</c>), so Windows never matches here.
    /// </summary>
    private static bool IsErrnoNoSuchProcess(Win32Exception exception) =>
        !OperatingSystem.IsWindows()
        && exception.NativeErrorCode == 3;

    /// <summary>
    ///     Never-throwing HasExited read; a disposed handle counts as gone. On Windows this is
    ///     true during the pre-signal window, not only after full termination.
    /// </summary>
    private bool IsProcessGone()
    {
        try
        {
            return HasExited;
        }
        catch (Exception)
        {
            // Disposed or invalid handle: gone.
            return true;
        }
    }

    /// <summary>
    ///     True only once the process handle has signaled, i.e. no threads remain. Unlike
    ///     HasExited this is false during the pre-signal window.
    /// </summary>
    private bool IsFullyTerminated()
    {
        try
        {
            return WaitForExit(0);
        }
        catch (Exception)
        {
            // Disposed or invalid handle: gone.
            return true;
        }
    }

    private void OnExited(object? sender, EventArgs e)
    {
        // base.ExitTime is local time; store UTC to match StartTime (DateTime.UtcNow).
        DateTime exitTime = base.ExitTime.ToUniversalTime();

        lock (_exitTimeSync)
        {
            // Single assignment: when a wait path already published the fallback value
            // first, keep it rather than racing a second write.
            if (ExitTime == default)
                ExitTime = exitTime;
        }
    }

    /// <summary>
    ///     Guarantees <see cref="ExitTime"/> holds a real timestamp once the process is known
    ///     to have exited. The Exited event callback that normally assigns it can run after
    ///     <see cref="Process.HasExited"/> flips true, so wait paths call this before returning;
    ///     otherwise readers (e.g. the <c>ProcessResult</c> built by ExternalProcess) race the
    ///     callback and can observe <c>default</c>, producing a bogus negative RuntimeDuration.
    ///     No-ops while the process is still running, so it is safe to call from clean-up paths.
    /// </summary>
    private void EnsureExitTime()
    {
        if (ExitTime != default)
            return;

        bool exited;
        try
        {
            exited = HasExited;
        }
        catch (ObjectDisposedException)
        {
            // Wait paths treat a disposed process as exited.
            exited = true;
        }
        catch (InvalidOperationException)
        {
            // No process associated; nothing to publish yet.
            exited = false;
        }

        if (!exited)
            return;

        lock (_exitTimeSync)
        {
            if (ExitTime != default)
                return;

            try
            {
                ExitTime = base.ExitTime.ToUniversalTime();
            }
            catch (ObjectDisposedException)
            {
                // Process handle already released (disposed externally); the wait paths treat that as exited,
                // so the best available timestamp is now.
                ExitTime = DateTime.UtcNow;
            }
            catch (InvalidOperationException)
            {
                ExitTime = DateTime.UtcNow;
            }
        }
    }

    internal event EventHandler Started;

    /// <summary>
    ///     Maps a <see cref="Win32Exception"/> thrown during process start to the
    ///     natural .NET exception type for the given <see cref="Win32Exception.NativeErrorCode"/>.
    /// </summary>
    /// <remarks>
    ///     Known codes: 2/3 → <see cref="FileNotFoundException"/>,
    ///     5 → <see cref="UnauthorizedAccessException"/>,
    ///     193 → <see cref="BadImageFormatException"/>.
    ///     All other codes rethrow the original <see cref="Win32Exception"/>, preserving its
    ///     <see cref="Win32Exception.NativeErrorCode"/> so callers can catch it specifically.
    /// </remarks>
    internal static Exception MapWin32ExceptionToStartFailureException(
        Win32Exception exception,
        string targetFilePath)
    {
        return exception.NativeErrorCode switch
        {
            // ERROR_FILE_NOT_FOUND (2) or ERROR_PATH_NOT_FOUND (3)
            2 or 3 =>
                new FileNotFoundException(
                    $"The file '{targetFilePath}' was not found.",
                    targetFilePath,
                    exception),

            // ERROR_ACCESS_DENIED (5)
            5 =>
                new UnauthorizedAccessException(
                    $"The current user does not have permission to execute the file '{targetFilePath}'.",
                    exception),

            // ERROR_BAD_EXE_FORMAT (193)
            193 =>
                new BadImageFormatException(
                    $"The file '{targetFilePath}' is not a valid executable image.",
                    exception),

            // Unknown codes — rethrow the original so callers can catch Win32Exception
            // and inspect NativeErrorCode rather than being forced into catch (Exception).
            _ => exception,
        };
    }

    public new bool Start()
    {
#if NET11_0
        // net11.0 leg, Windows/macOS ONLY: StartSuspended is annotated for those two platforms and the runtime throws
        // PlatformNotSupportedException elsewhere — Linux/FreeBSD have no create-suspended OS primitive — so the property is never
        // even assigned on those platforms. Shell-executed starts are excluded because StartSuspended cannot be combined
        // with UseShellExecute (the runtime throws); those keep the legacy suspend → apply → resume cycle in OnStarted, as do
        // Linux/FreeBSD on every start.
        if ((OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            && !StartInfo.UseShellExecute)
        {
            StartInfo.StartSuspended = true;
            _awaitingInitialResume = true;
        }
#endif
        try
        {
#if NET11_0
            // Opened here, not at construction. An unstarted wrapper holds no
            // native handles, and Start's finally releases them.
            if (_nullStandardHandles)
                OpenNullStandardHandles();
#endif
            HasStarted = base.Start();
        }
        catch(Win32Exception exception)
        {
            HasStarted = false;
            throw MapWin32ExceptionToStartFailureException(exception, StartInfo.FileName);
        }
#if NET11_0
        finally
        {
            // The child received duplicated copies at start. Close the parent's handles
            // whether the child launched or not; the next start opens its own.
            DisposeStandardHandles();
        }
#endif

        if (!HasStarted)
            throw new InvalidOperationException($"Process with Target File Name of '{StartInfo.FileName}' could not be started.");

        // Cache StandardOutput/StandardError StreamReaders and the child's stdin writer while the process is still guaranteed alive.
        // These properties internally call EnsureState, which in .NET 10 throws InvalidOperationException("process has exited") on
        // fast-exiting processes (e.g. `which dotnet`) that exit before the next line of code runs. Touching them here means downstream
        // code that reads from the cached readers — or closes the cached stdin writer — works even if the process has already exited.
        try
        {
            _ = StandardOutput;
            _ = StandardError;
            _cachedStdInWriter = StandardInput;
        }
        catch (InvalidOperationException)
        {
            // Process exited before we could cache the stream readers. Downstream code must tolerate an exited process (see HasExited guards).
        }

        // Capture Id (safe after Start) and ProcessName (throws if exited). base.Id does not throw on exit; base.ProcessName does.
        Id = base.Id;

        // Fast-exiting processes (e.g. `which dotnet`) can exit between the HasExited check and the base.ProcessName call, so guard with a
        // try/catch as well. Fall back to StartInfo.FileName in that case.
        try
        {
            ProcessName = base.ProcessName;
        }
        catch (InvalidOperationException)
        {
            ProcessName = StartInfo.FileName;
        }

        StartTime = DateTime.UtcNow;
        Started?.Invoke(this, EventArgs.Empty);

        return HasStarted;
    }

    /// <summary>
    /// Suspends the current process. Routes to the platform-specific implementation.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when an attempt is made to suspend a process that has already exited.
    /// </exception>
    /// <remarks>
    /// This method uses platform-specific mechanisms to suspend a process and is supported
    /// on Windows, macOS, Linux, and FreeBSD. It is not supported on iOS, tvOS, or browser platforms.
    /// </remarks>
    internal void SuspendProcess()
    {
        if (HasExited)
            throw new InvalidOperationException(Resources.Exceptions_Process_Suspension_CannotSuspendExited);

        ProcessControlAdapter.SuspendProcess(this);
    }

    /// <summary>
    /// Resumes the execution of the current process. Routes to the platform-specific implementation.
    /// </summary>
    /// <param name="skipExitedGuard">
    /// OnStarted's finally only: HasExited can be true while threads are still frozen.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the child has exited and <paramref name="skipExitedGuard"/> is false.
    /// </exception>
    /// <remarks>
    /// This method uses platform-specific mechanisms to resume a suspended process
    /// and is supported on Windows, macOS, Linux, and FreeBSD. It is not supported on iOS, tvOS, or browser platforms.
    /// </remarks>
    internal void ResumeProcess(bool skipExitedGuard = false)
    {
        if (!skipExitedGuard && HasExited)
            throw new InvalidOperationException(Resources.Exceptions_Process_CannotResumeExited);

#if NET11_0
        // One-shot creation-suspended release; the flag stays set on failure so the next
        // call retries. Later resumes take the adapter route.
        if (_awaitingInitialResume && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
        {
            SafeHandle.Resume();
            _awaitingInitialResume = false;
            return;
        }
#endif

        ProcessControlAdapter.ResumeProcess(this);
    }

    #region Piping Standard Inputs and Outputs
    /// <summary>
    ///     Copies bytes from a caller-owned source stream into the child's standard input pipe,
    ///     then closes the child's stdin write end so the child receives end-of-file on every
    ///     exit path of the piping (successful copy, cancellation, or source-stream error).
    /// </summary>
    /// <remarks>
    ///     The source is the caller's flushed <c>StandardInput.BaseStream</c>. This method copies
    ///     its bytes from the current position and applies no encoding. The close targets only
    ///     the child's pipe write end and uses the writer cached by <c>Start()</c>, so a child
    ///     that exits during the copy cannot defeat cleanup by making the
    ///     <c>StandardInput</c> property throw. The property is read only when the cache is
    ///     empty. The caller-owned source stream is never closed or disposed by this method.
    ///     All exceptions propagate to the caller.
    /// </remarks>
    /// <param name="source">The stream from which to read the standard input data.</param>
    /// <param name="cancellationToken">A cancellation token that aborts the copy.</param>
    /// <returns>A task that represents the asynchronous piping operation.</returns>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    [UnsupportedOSPlatform("browser")]
    internal async Task PipeStandardInputAsync(Stream source,
        CancellationToken cancellationToken)
    {
        if (StartInfo.RedirectStandardInput)
        {
            try
            {
                await source.CopyToAsync(StandardInput.BaseStream, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Close the cached writer so EOF is delivered even if the child exited
                // during the copy and the StandardInput property now throws. The
                // property is a fallback for starts that could not cache the writer.
                StreamWriter writer = _cachedStdInWriter ?? StandardInput;
                writer.Close();
            }
        }
    }
    
    /// <summary>
    ///     Asynchronously retrieves the standard output stream from a specified process.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation, containing the standard output stream.</returns>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    [UnsupportedOSPlatform("browser")]
    internal async Task<Stream> PipeStandardOutputAsync(CancellationToken cancellationToken)
    {
        Stream destination = new MemoryStream();
        bool completed = false;

        try
        {
            if (StartInfo.RedirectStandardOutput)
                if (StandardOutput != StreamReader.Null)
                    await StandardOutput.BaseStream.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);

            destination.Position = 0;
            completed = true;
            return destination;
        }
        finally
        {
            // On the fault path only: on success the caller owns the returned stream.
            if (!completed)
                await destination.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Asynchronously retrieves the standard error stream from a specified process.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation, containing the standard error stream.</returns>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    [UnsupportedOSPlatform("browser")]
    internal async Task<Stream> PipeStandardErrorAsync(CancellationToken cancellationToken)
    {
        Stream destination = new MemoryStream();
        bool completed = false;

        try
        {
            if (StartInfo.RedirectStandardError)
                if (StandardError != StreamReader.Null)
                    await StandardError.BaseStream.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);

            destination.Position = 0;
            completed = true;
            return destination;
        }
        finally
        {
            // On the fault path only: on success the caller owns the returned stream.
            if (!completed)
                await destination.DisposeAsync().ConfigureAwait(false);
        }
    }
    #endregion

    #region Buffered truncation-aware capture

    /// <summary>
    ///     Asynchronously reads both redirected streams into strings, truncating each at its optional
    ///     per-stream byte cap (discarding the remainder beyond the limit).
    /// </summary>
    /// <remarks>
    ///     This is a distinct overload of the base buffered-capture method on <see cref="Process"/>;
    ///     the inherited method is NOT overridden. The cap parameter accepts these values:
    ///     <list type="bullet">
    ///         <item><c>null</c>: no cap is applied; the stream is read in full.</item>
    ///         <item>Negative value: no cap is applied; equivalent to <c>null</c>.</item>
    ///         <item><c>0</c>: a valid zero-byte cap producing empty text with the truncated flag set.</item>
    ///         <item>Positive value: the stream is read up to that many bytes, then truncated.</item>
    ///     </list>
    /// </remarks>
    /// <param name="cancellationToken">A cancellation token for the read operations.</param>
    /// <param name="maxStandardOutputBytes">Optional byte cap for standard output; value spellings are described above.</param>
    /// <param name="maxStandardErrorBytes">Optional byte cap for standard error; same semantics as <paramref name="maxStandardOutputBytes"/>.</param>
    /// <returns>
    ///     A tuple containing the captured standard output, standard error, and a flag indicating
    ///     whether either stream was truncated.
    /// </returns>
    internal async Task<(string StandardOutput, string StandardError, bool WasTruncated)> ReadAllTextAsync(
        CancellationToken cancellationToken,
        long? maxStandardOutputBytes = null,
        long? maxStandardErrorBytes = null)
    {
        Task<(string Text, bool Truncated)> standardOutputTask =
            ReadStreamCappedAsync(StandardOutput, StartInfo.RedirectStandardOutput, maxStandardOutputBytes, cancellationToken);
        Task<(string Text, bool Truncated)> standardErrorTask =
            ReadStreamCappedAsync(StandardError, StartInfo.RedirectStandardError, maxStandardErrorBytes, cancellationToken);

        // The pair of capture tasks completes together; awaiting WhenAll once keeps the
        // fault-propagation shape while avoiding three awaits of the same tasks.
        await Task.WhenAll(standardOutputTask, standardErrorTask).ConfigureAwait(false);

        // Both tasks are guaranteed completed here (WhenAll only completes that way);
        // reading .Result on a completed task never blocks or degrades fault behavior.
        (string Text, bool Truncated) standardOutput = standardOutputTask.Result;
        (string Text, bool Truncated) standardError = standardErrorTask.Result;

        return (standardOutput.Text,
            standardError.Text,
            standardOutput.Truncated || standardError.Truncated);
    }

    /// <summary>
    ///     Reads a redirected stream into a string, copying at most <paramref name="maxBytes"/> bytes and
    ///     discarding any remainder (lossy truncation).
    /// </summary>
    /// <remarks>
    ///     <paramref name="maxBytes"/> accepts the same value spellings as
    ///     <c>ReadAllTextAsync</c> above. Multibyte sequences that straddle the cap boundary
    ///     are decoded incrementally so that split trailing bytes are held back and dropped
    ///     cleanly (no U+FFFD replacement characters).
    /// </remarks>
    private static async Task<(string Text, bool Truncated)> ReadStreamCappedAsync(
        StreamReader reader, bool redirected, long? maxBytes, CancellationToken cancellationToken)
    {
        // Transfer-size buffers come from the shared pool so repeated invocations of the buffered capture path do not alloc per call
        // (process spawns are frequent in batched/parallel usage, and GC pressure grows with concurrent captures).
        const int TransferBufferSize = 8192;

        if (!redirected || reader == StreamReader.Null)
            return (string.Empty, false);

        Encoding encoding = reader.CurrentEncoding;
        Stream stream = reader.BaseStream;

        // null or negative = no truncation cap
        if (maxBytes is null or < 0)
        {
            using MemoryStream memoryStream = new();
            await stream.CopyToAsync(memoryStream, cancellationToken).ConfigureAwait(false);

            // Decode directly from the MemoryStream's underlying buffer instead of ToArray(): GetString over the same byte range preserves the previous
            // semantics byte-for-byte while skipping a full-size duplicate copy of the captured output (the string allocation itself is unavoidable).
            int finalLength = (int)memoryStream.Length;
            return (encoding.GetString(memoryStream.GetBuffer().AsSpan(0, finalLength)), false);
        }

        // 0 = valid zero-byte cap: empty text, truncated flag set
        if (maxBytes == 0)
        {
            // Drain any existing data so the pipe is fully consumed.
            byte[] drainBuffer = ArrayPool<byte>.Shared.Rent(TransferBufferSize);
            try
            {
                while (await stream.ReadAsync(drainBuffer, cancellationToken).ConfigureAwait(false) > 0)
                {
                    // Remainder is discarded.
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(drainBuffer);
            }

            return (string.Empty, true);
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(TransferBufferSize);
        try
        {
            long totalBytes = 0;
            bool truncated = false;

            using MemoryStream outputStream = new();

            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                long room = maxBytes.Value - totalBytes;

                if (room <= 0)
                {
                    truncated = true;
                    break;
                }

                int bytesToCopy = (int)Math.Min(bytesRead, room);
                await outputStream.WriteAsync(buffer.AsMemory(0, bytesToCopy), cancellationToken).ConfigureAwait(false);
                totalBytes += bytesToCopy;

                if (bytesToCopy < bytesRead)
                {
                    truncated = true;
                    break;
                }
            }

            // Drain any remainder so the pipe is fully consumed even when truncated.
            while (truncated && (_ = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                // Remainder is discarded.
            }

            // Decode the accumulated bytes with one decoder pass: GetBuffer() exposes the MemoryStream's storage (removing the ToArray() full-copy)
            // and string.Create writes the characters straight into the final string (removing the char[] intermediate and its second copy).
            // GetCharCount/GetChars without flush reproduce the previous incremental-decoding semantics exactly.
            Decoder decoder = encoding.GetDecoder();
            byte[] outputBytes = outputStream.GetBuffer();
            int outputLength = (int)outputStream.Length;
            int charCount = decoder.GetCharCount(outputBytes.AsSpan(0, outputLength), flush: false);

            string text = string.Create(charCount, (decoder, outputBytes, outputLength),
                static (chars, state) =>
                {
                    state.decoder.GetChars(state.outputBytes.AsSpan(0, state.outputLength), chars, flush: false);
                });

            return (text, truncated);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    #endregion

    internal void ForcefulExit(bool skipExitedGuard = false)
    {
        if (!skipExitedGuard && HasExited)
            return;

        try
        {
            Kill(true);
        }
        catch (InvalidOperationException)
        {
            // Process exited between the HasExited check and Kill(true); nothing to do.
        }
        catch (Win32Exception)
        {
            // Process handle may be invalid or access denied; nothing more we can do.
        }
    }
    
    /// <summary>
    ///     Captures a point-in-time snapshot of this process's state for diagnostic purposes.
    ///     Safe to call even if the process has exited or been disposed; returns best-effort
    ///     values (zeros / <c>false</c>) when state cannot be read.
    /// </summary>
    /// <returns>A <see cref="ProcessDiagnostic"/> describing the current state.</returns>
    internal ProcessDiagnostic CaptureDiagnostic()
    {
        bool hasExited;
        int? exitCode = null;
        try
        {
            hasExited = HasExited;
        }
        catch
        {
            hasExited = false;
        }

        if (hasExited)
        {
            try
            {
                exitCode = ExitCode;
            }
            catch
            {
                exitCode = null;
            }
        }

        bool isSuspended = false;
        if (!hasExited && Id > 0)
        {
            try
            {
                using Process found = GetProcessById(Id);
                ProcessThreadCollection threads = found.Threads;
                if (threads.Count > 0)
                {
                    bool allSuspended = true;
                    foreach (ProcessThread thread in threads)
                    {
                        if (thread.ThreadState != System.Diagnostics.ThreadState.Wait || thread.WaitReason != ThreadWaitReason.Suspended)
                        {
                            allSuspended = false;
                            break;
                        }
                    }
                    isSuspended = allSuspended;
                }
            }
            catch
            {
                isSuspended = false;
            }
        }

#if NET11_0
       bool awaitingInitialResume = _awaitingInitialResume;
#else
        const bool awaitingInitialResume = false;
#endif

        TimeSpan elapsed;
        try
        {
            elapsed = DateTime.UtcNow - StartTime;
        }
        catch
        {
            elapsed = TimeSpan.Zero;
        }

        return new ProcessDiagnostic(
            ProcessId: Id,
            HasExited: hasExited,
            ExitCode: exitCode,
            IsSuspended: isSuspended,
            AwaitingInitialResume: awaitingInitialResume,
            Elapsed: elapsed,
            CapturedAtUtc: DateTime.UtcNow);
    }

    #region Cancellation Methods
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    internal async Task WaitForExitOrTimeoutAsync(
        ProcessExitConfiguration processExitConfiguration,
        CancellationToken cancellationToken = default)
    {
        // Disabled policy or a non-positive threshold: no timeout to enforce.
        if (!processExitConfiguration.TimeoutPolicy.Enabled
            || processExitConfiguration.TimeoutPolicy.TimeoutThreshold <= TimeSpan.Zero)
        {
            await WaitForExitOrCancellationAsync(processExitConfiguration,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        switch (processExitConfiguration.TimeoutPolicy.TimeoutExitBehaviour)
        {
            case ProcessExitBehaviour.WaitForExit:
            {
                await WaitForExitOrCancellationAsync(processExitConfiguration,
                    cancellationToken).ConfigureAwait(false);
                return;
            }
            case ProcessExitBehaviour.GracefulExit:
            default:
            {
                await WaitForExitOrGracefulTimeoutAsync(processExitConfiguration,
                    cancellationToken).ConfigureAwait(false);
                return;
            }
            case ProcessExitBehaviour.ForcefulExit:
            {
                await WaitForExitOrForcefulTimeoutAsync(processExitConfiguration,
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task WaitForExitOrCancellationAsync(
        ProcessExitConfiguration processExitConfiguration,
        CancellationToken cancellationToken = default)
    {
        await WaitForExitCoreAsync(processExitConfiguration, cancellationToken, isGraceful: false).ConfigureAwait(false);
    }
    
    /// <summary>
    ///     Asynchronously waits for the process to exit or for the exit configuration's timeout policy
    ///     threshold to be exceeded, whichever is sooner.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if the timeout threshold is less than 0.</exception>
    /// <exception cref="NotSupportedException">Thrown if run on a remote computer or device.</exception>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    internal async Task WaitForExitOrGracefulTimeoutAsync(
        ProcessExitConfiguration exitConfiguration, CancellationToken cancellationToken,
        bool fallbackToForceful = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(
            exitConfiguration.TimeoutPolicy.TimeoutThreshold, TimeSpan.Zero,
            nameof(exitConfiguration));

        // Disabled policy: no threshold to interrupt at, so wait for exit or cancellation.
        if (!exitConfiguration.TimeoutPolicy.Enabled)
        {
            await WaitForExitOrCancellationAsync(exitConfiguration, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await WaitForExitCoreAsync(exitConfiguration, cancellationToken, isGraceful: true, fallbackToForceful).ConfigureAwait(false);
    }

    /// <summary>
    ///     Waits for the process to exit without blocking on stream EOF.
    ///     <para>
    ///     The base-class <see cref="Process.WaitForExitAsync(CancellationToken)"/> always calls
    ///     <c>WaitUntilOutputEOF</c> after exit detection, which blocks indefinitely when
    ///     redirected stdout/stderr pipes are held open by grandchild or unrelated processes
    ///     (see dotnet/runtime#51277). This method avoids that by polling <see cref="Process.HasExited"/>
    ///     via <see cref="Task.Delay(int, CancellationToken)"/>, which never blocks on stream EOF.
    ///     </para>
    /// </summary>
    private async Task WaitForExitSafeAsync(CancellationToken cancellationToken)
    {
        const int pollIntervalMs = 200;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (HasExited)
                {
                    // The Exited event callback may not have run yet; publish ExitTime before
                    // returning so result readers never see default.
                    EnsureExitTime();
                    return;
                }
            }
            catch (ObjectDisposedException)
            {
                // Process was disposed externally; treat as exited.
                EnsureExitTime();
                return;
            }

            await Task.Delay(pollIntervalMs, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    ///     Marks <paramref name="task"/>'s eventual fault as observed without propagating it to
    ///     this call stack, so it can never surface later as an unobserved
    ///     <see cref="TaskScheduler.UnobservedTaskException"/>. Safe to call on tasks that have
    ///     not completed yet: the continuation observes the fault whenever it arrives.
    /// </summary>
    /// <param name="task">The task whose fault must be observed.</param>
    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            static faulted => _ = faulted.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    ///     Resolves a token that was already cancelled when the wait was entered. No cancellation
    ///     machinery was armed, so the child is resolved under the configured
    ///     <see cref="ProcessExitConfiguration.RequestedCancellationExitBehaviour"/> exactly as a
    ///     mid-run caller cancellation is, and the exit configuration decides whether the
    ///     <see cref="OperationCanceledException"/> reaches the caller.
    /// </summary>
    /// <remarks>
    ///     A started child is never left running: the configured exit behaviour either waits for
    ///     it or terminates it. Nothing is killed when no child was started. The semaphore was
    ///     never acquired on this path, so this method does not release it.
    /// </remarks>
    /// <param name="processExitConfiguration">The exit configuration governing the resolution.</param>
    /// <param name="oce">The cancellation exception raised by the semaphore acquire.</param>
    private async Task ResolvePreCancelledTokenAsync(
        ProcessExitConfiguration processExitConfiguration, OperationCanceledException oce)
    {
        long expectedExitTick = CancellationHelper.CalculateExpectedExitTick(processExitConfiguration);
        ProcessDiagnostic diagnostic = CaptureDiagnostic();

        // Persist the reason before the exit behaviour can throw so Canceled stays true on
        // every path, matching CancelWithInterrupt's ordering.
        _cancellationReason = CancellationReason.RequestedCancellation;

        if (HasStarted)
        {
            await HandleCancellationMode(processExitConfiguration,
                CancellationReason.RequestedCancellation,
                processExitConfiguration.TimeoutPolicy.TimeoutThreshold).ConfigureAwait(false);
        }

        // A forceful exit returns before the OS reaps the child. Poll as the wait paths do
        // so ExitCode and ExitTime are readable when the caller builds the result. A wrapper
        // that never started has nothing to reap, so the poll is skipped entirely.
        if (HasStarted)
        {
            bool exited;
            try { exited = HasExited; }
            catch (ObjectDisposedException) { exited = true; }
            catch (InvalidOperationException) { exited = false; }

            if (!exited)
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(5);
                while (true)
                {
                    try { exited = HasExited; }
                    catch (ObjectDisposedException) { exited = true; }
                    catch (InvalidOperationException) { exited = false; }
                    if (exited || DateTime.UtcNow >= deadline)
                        break;
                    try { await Task.Delay(25, CancellationToken.None).ConfigureAwait(false); }
                    catch { break; }
                }
            }
        }

        EnsureExitTime();

        CancellationHelper.HandleCancellationExceptions(expectedExitTick,
            CancellationReason.RequestedCancellation, processExitConfiguration, oce, diagnostic);
    }

    /// <summary>
    ///     Unified critical section for wait+cancel flows. Owns the semaphore acquire/release pair.
    ///     <paramref name="isGraceful"/> selects between pure-cancellation and graceful-timeout behaviour.
    /// </summary>
    private async Task WaitForExitCoreAsync(
        ProcessExitConfiguration processExitConfiguration, CancellationToken cancellationToken,
        bool isGraceful, bool fallbackToForceful = true)
    {
        bool semaphoreAcquired;
        try
        {
            semaphoreAcquired = await _cancellationSemaphore.WaitAsync(0, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException oce)
        {
            // A pre-cancelled token never armed this wait's cancellation. Resolve it like a
            // mid-run caller cancellation so the exit configuration decides between a Canceled
            // result and a normalized exception, and a started child is never left running.
            await ResolvePreCancelledTokenAsync(processExitConfiguration, oce).ConfigureAwait(false);
            return;
        }

        if (!semaphoreAcquired)
        {
            // Another cancellation is already in progress, wait for it to complete
            await WaitForExitSafeAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        // Captured before the wait so exception handling measures how far the cancellation resolved from the expected exit time.
        long expectedExitTick = CancellationHelper.CalculateExpectedExitTick(processExitConfiguration);

        // Set when the caller's token causes the OCE. CancelWithInterrupt resolves the exit under
        // RequestedCancellationExitBehaviour, so the finally below leaves that path alone. Genuine
        // failures keep the forceful fallback.
        bool callerCancellationHandled = false;

        try
        {
            if (isGraceful)
            {
                // Capture the cancellation task so its completion (and the resulting _cancellationReason assignment) can be awaited explicitly below.
                Task<bool> cancelWithInterruptTask = CancelWithInterrupt(
                    processExitConfiguration.TimeoutPolicy.TimeoutThreshold, processExitConfiguration, cancellationToken);

                Task firstExitWatch = WaitForExitSafeAsync(cancellationToken);
                await Task.WhenAny([firstExitWatch, cancelWithInterruptTask]).ConfigureAwait(false);

                // ProcessTimeoutPolicy rejects out-of-range thresholds at construction. A custom
                // configuration can still supply one, so check the value before the int cast and
                // Task.Delay. This raises the argument error here instead of mid-wait.
                double timeoutSeconds = processExitConfiguration.TimeoutPolicy.TimeoutThreshold.TotalSeconds;
                if (timeoutSeconds is < 0 or > int.MaxValue)
                    throw new ArgumentException(
                        $"TimeoutThreshold must be between zero and {int.MaxValue} seconds.",
                        nameof(processExitConfiguration));

                Task interruptGraceDelay = Task.Delay(
                    TimeSpan.FromSeconds(CalculatePostInterruptGracePeriodSeconds((int)timeoutSeconds)),
                    cancellationToken);
                Task secondExitWatch = WaitForExitSafeAsync(cancellationToken);
                await Task.WhenAny([interruptGraceDelay, secondExitWatch]).ConfigureAwait(false);

                // Task.WhenAny never surfaces candidate faults; observe them without propagating. Policy-approved propagation
                // is the interrupt task's job (below), so the default CancellationThrowsException=false configuration still does not throw OCE.
                ObserveFault(firstExitWatch);
                ObserveFault(interruptGraceDelay);
                ObserveFault(secondExitWatch);

                // Await the interrupt/timeout resolution so _cancellationReason is persisted before the caller reads Cancelled,
                // and so a cancellation fault CancellationHelper approved for propagation surfaces every time rather than depending on timing.
                // A completed task is always safe to await; skipping a still-running one is reserved for the natural-exit race,
                // where the wait succeeded unrelated to cancellation and the late fault is only observed.
                if (cancelWithInterruptTask.IsCompleted
                    || !HasExited
                    || cancellationToken.IsCancellationRequested)
                {
                    await cancelWithInterruptTask.ConfigureAwait(false);
                }
                else
                {
                    ObserveFault(cancelWithInterruptTask);
                }

                if (!HasExited && fallbackToForceful)
                    ForcefulExit();
            }
            else
            {
                await WaitForExitSafeAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!isGraceful)
        {
            callerCancellationHandled = cancellationToken.IsCancellationRequested;
            await CancelWithInterrupt(TimeSpan.Zero,
                processExitConfiguration, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!isGraceful)
        {
            ProcessDiagnostic diagnostic1 = CaptureDiagnostic();
            CancellationHelper.HandleCancellationExceptions(
                expectedExitTick,
                CancellationReason.RequestedCancellation, processExitConfiguration,
                exception, diagnostic1);
        }
        finally
        {
            // CancelWithInterrupt resolves caller-requested cancellation. This fallback applies to
            // unresolved exits and genuine failures. The bounded reaping poll below still runs for
            // every path.
            if (!HasExited && !isGraceful && !callerCancellationHandled)
                ForcefulExit();

            // ForcefulExit (Kill) returns before the OS has reaped the child, so a caller reading ExitCode
            // immediately after this method returns could otherwise observe "process must exit before requested
            // information can be determined". Poll for actual termination (bounded) before returning; re-issue the
            // forceful kill if the first attempt did not take.
            bool exited;
            try { exited = HasExited; }
            catch (ObjectDisposedException) { exited = true; }
            catch (InvalidOperationException) { exited = false; }

            if (!exited)
            {
                try { ForcefulExit(); }
                catch (InvalidOperationException) { /* already exited */ }
                catch (Win32Exception) { /* access denied / no such process */ }
                DateTime deadline = DateTime.UtcNow.AddSeconds(5);
                while (true)
                {
                    try { exited = HasExited; }
                    catch (ObjectDisposedException) { exited = true; }
                    catch (InvalidOperationException) { exited = false; }
                    if (exited || DateTime.UtcNow >= deadline)
                        break;
                    try { await Task.Delay(25, CancellationToken.None).ConfigureAwait(false); }
                    catch { break; }
                }
            }

            // Belt-and-braces for returns that skipped the exit watches (e.g. a swallowed exception): once the process is known exited, publish ExitTime.
            EnsureExitTime();

            _cancellationSemaphore.Release();
        }
    }
    
    /// <summary>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"></exception>
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    internal async Task WaitForExitOrForcefulTimeoutAsync(
        ProcessExitConfiguration exitConfiguration, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(exitConfiguration.TimeoutPolicy.TimeoutThreshold, TimeSpan.Zero,
            nameof(exitConfiguration));

        long expectedExitTick = CancellationHelper.CalculateExpectedExitTick(exitConfiguration.TimeoutPolicy.TimeoutThreshold);

        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            // A disabled timeout policy never arms the timer, so the wait below is bounded only by the caller's token
            // and the process's own exit, the same behaviour ProcessTimeoutPolicy.None already exhibited for a zero threshold.
            if (exitConfiguration.TimeoutPolicy.Enabled && exitConfiguration.TimeoutPolicy.TimeoutThreshold > TimeSpan.Zero)
                cts.CancelAfter(exitConfiguration.TimeoutPolicy.TimeoutThreshold);

            CancellationToken actualCancellationToken = cts.Token;

            bool semaphoreAcquired;
            try
            {
                semaphoreAcquired = await _cancellationSemaphore.WaitAsync(0, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException oce)
            {
                // Same pre-cancelled-token gap as WaitForExitCoreAsync. Resolve it through
                // the configured exit behaviour instead of forcing an unconditional throw.
                await ResolvePreCancelledTokenAsync(exitConfiguration, oce).ConfigureAwait(false);
                return;
            }

            if (!semaphoreAcquired)
            {
                // Another cancellation is already in progress, wait for it to complete
                await WaitForExitSafeAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            try
            {
                await WaitForExitSafeAsync(actualCancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                // Classify by token ownership, not clock timing: the linked source is cancelled only by this wait's kill timer (or the caller's token, which
                // the classifier rules out first), so "timer cancelled, caller not" is a timeout no matter how far ahead of the deadline the OS delivered it.
                // Clock-based classification here required a delivery-grace window that Windows CI timers exceeded, misclassifying on-time timeouts as
                // CancellationReason.NotKnown (see GetCancellationReasonFromTokens).
                CancellationReason cancellationReason =
                    CancellationHelper.GetCancellationReasonFromTokens(cancellationToken, actualCancellationToken);

                // Persist the reason BEFORE the propagation decision; see CancelWithInterrupt for why the assignment must not sit after HandleCancellationExceptions.
                _cancellationReason = cancellationReason;

                ProcessDiagnostic diagnostic2 = CaptureDiagnostic();
                CancellationHelper.HandleCancellationExceptions(expectedExitTick, cancellationReason, exitConfiguration, exception, diagnostic2);
            }
            finally
            {
                try
                {
                    ForcefulExit();
                }
                catch (Exception)
                {
                    // Best-effort kill; swallow any exception to avoid masking the original.
                }

                // The wait can end via the timeout/cancel exception path rather than a confirmed exit; publish ExitTime once the kill has landed.
                EnsureExitTime();

                _cancellationSemaphore.Release();
            }
        }
        finally
        {
            // Disposed on every exit path, including a throw from the semaphore wait with an already-cancelled token, so the linked token registration never leaks.
            cts.Dispose();
        }
    }
    
    /// <summary>
    ///     Sends an interrupt signal to the child process.
    ///     <remarks>Caller must already hold <c>_cancellationSemaphore</c>.</remarks>
    /// </summary>
    /// <exception cref="PlatformNotSupportedException"></exception>
    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    private async Task<bool> CancelWithInterrupt(TimeSpan timeoutThreshold,
        ProcessExitConfiguration exitConfiguration, CancellationToken cancellationToken)
    {
        bool cancellationSuccess;
        bool skipFinallyForcefulExit = false;

        // Captured before the wait so exception handling measures how far the
        // cancellation resolved from the expected exit time.
        long expectedExitTick = CancellationHelper.CalculateExpectedExitTick(timeoutThreshold);

        try
        {
            await Task.Delay(timeoutThreshold, cancellationToken).ConfigureAwait(false);

            if (HasExited)
                return true;

            // Reaching this point means the delay elapsed without the token being cancelled, i.e. a graceful timeout.
            // Persist the resolved reason before sending the interrupt so Cancelled can be computed from it afterward.
            _cancellationReason = CancellationReason.Timeout;

            return await ProcessControlAdapter.SendInterruptSignalAsync(this,
                CancellationReason.Timeout, exitConfiguration, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Compute the cancellation reason at the catch point where the token is known-cancelled.
            CancellationReason cancellationReason =
                CancellationHelper.GetCancellationReason(expectedExitTick, cancellationToken);

            // Persist the reason BEFORE the propagation decision: on approved-throw configurations HandleCancellationExceptions
            // below throws, and an assignment placed after it would be unreachable — leaving Cancelled false even though
            // the cancellation machinery performed the termination.
            _cancellationReason = cancellationReason;

            // Capture the child state BEFORE HandleCancellationMode runs: its forceful-exit
            // branches kill the child, and the propagated exception must record the state at
            // cancellation time (e.g. still suspended) rather than a post-kill snapshot.
            ProcessDiagnostic diagnostic3 = CaptureDiagnostic();

            cancellationSuccess = await HandleCancellationMode(
                exitConfiguration, cancellationReason, timeoutThreshold).ConfigureAwait(false);

            // HandleCancellationMode resolves the caller cancellation through an interrupt and
            // grace period, a wait for exit, or an immediate kill. Set the flag before the
            // propagation decision, which can throw. The finally then leaves the child to that
            // resolution.
            skipFinallyForcefulExit = cancellationReason is CancellationReason.RequestedCancellation;

            CancellationHelper.HandleCancellationExceptions(expectedExitTick,
                cancellationReason,
                exitConfiguration, exception, diagnostic3);
        }
        finally
        {
            if (!skipFinallyForcefulExit && !HasExited)
                ForcefulExit();
        }

        return cancellationSuccess;
    }
    
    /// <summary>
    ///     Delivers the interrupt for a caller-requested graceful cancellation. The child has the
    ///     grace period to exit. This method force-kills a child that is still running afterwards.
    /// </summary>
    /// <remarks>
    ///     Caller must already hold <c>_cancellationSemaphore</c>. The caller's token is already
    ///     cancelled at this point. Both the signal delivery and the grace wait use
    ///     <see cref="CancellationToken.None"/>. A cancelled token would abort the wait before the
    ///     child could honour the interrupt.
    /// </remarks>
    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    private async Task WaitForGracefulCancellationAsync(ProcessExitConfiguration exitConfiguration,
        TimeSpan timeoutThreshold)
    {
        if (HasExited)
            return;

        await ProcessControlAdapter.SendInterruptSignalAsync(this,
            CancellationReason.RequestedCancellation, exitConfiguration,
            CancellationToken.None).ConfigureAwait(false);

        int graceSeconds = CalculatePostInterruptGracePeriodSeconds((int)timeoutThreshold.TotalSeconds);
        Task graceDelay = Task.Delay(TimeSpan.FromSeconds(graceSeconds), CancellationToken.None);
        Task exitWatch = WaitForExitSafeAsync(CancellationToken.None);
        await Task.WhenAny([graceDelay, exitWatch]).ConfigureAwait(false);
        ObserveFault(graceDelay);
        ObserveFault(exitWatch);

        if (!HasExited)
            ForcefulExit();
    }

    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    private async Task<bool> HandleCancellationMode(ProcessExitConfiguration exitConfiguration,
        CancellationReason cancellationReason, TimeSpan timeoutThreshold)
    {
        switch (cancellationReason)
        {
            case CancellationReason.Timeout:
            {
                // CancelWithInterrupt already sent the interrupt for a timer-driven graceful
                // cancellation. WaitForExitCoreAsync handles the grace period and forceful
                // fallback. This path is unchanged.
                switch (exitConfiguration.TimeoutPolicy.TimeoutExitBehaviour)
                {
                    case ProcessExitBehaviour.ForcefulExit:
                    {
                        if (!HasExited)
                            ForcefulExit();

                        return true;
                    }
                    default:
                        return HasExited;
                }
            }
            case CancellationReason.RequestedCancellation or CancellationReason.NotKnown:
            default:
            {
                // An explicit caller cancellation follows RequestedCancellationExitBehaviour.
                // NotKnown comes from a genuine failure and keeps the legacy forceful fallback.
                bool callerCancellation = cancellationReason is CancellationReason.RequestedCancellation;

                switch (exitConfiguration.RequestedCancellationExitBehaviour)
                {
                    case ProcessExitBehaviour.ForcefulExit:
                    {
                        if (!HasExited)
                            ForcefulExit();

                        return true;
                    }
                    case ProcessExitBehaviour.GracefulExit:
                    {
                        if (callerCancellation)
                            await WaitForGracefulCancellationAsync(exitConfiguration, timeoutThreshold)
                                .ConfigureAwait(false);

                        return HasExited;
                    }
                    case ProcessExitBehaviour.WaitForExit:
                    {
                        if (callerCancellation)
                        {
                            // The child decides when to exit. The caller's token is cancelled, so
                            // the wait uses no cancellation token. It ends when the child exits
                            // and never kills the child.
                            await WaitForExitSafeAsync(CancellationToken.None).ConfigureAwait(false);
                            return true;
                        }

                        break;
                    }
                    default:
                        throw new ArgumentOutOfRangeException(nameof(exitConfiguration),
                            exitConfiguration.RequestedCancellationExitBehaviour,
                            Resources.Exceptions_ProcessExitBehaviour_InvalidExitBehaviour);
                }

                break;
            }
        }

        return false;
    }
    #endregion
}