// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using FineTune.Interop;
using Microsoft.Win32;

namespace FineTune.Services;

/// <summary>Command-line activation forwarded to the primary instance.</summary>
/// <param name="Urls">finetune:// URLs to execute through <see cref="UrlHandler"/>.</param>
/// <param name="ShowPopup">True for a plain re-launch (show the tray popup).</param>
/// <param name="Background">Started by "Launch at Login" (stay hidden).</param>
public sealed record ActivationArguments(IReadOnlyList<string> Urls, bool ShowPopup, bool Background)
{
    public static ActivationArguments Parse(IEnumerable<string>? args)
    {
        var urls = new List<string>();
        bool background = false;
        foreach (var raw in args ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string a = raw.Trim().Trim('"');
            if (UrlHandler.IsFineTuneUrl(a)) urls.Add(a);
            else if (string.Equals(a, LaunchAtLoginService.BackgroundArgument, StringComparison.OrdinalIgnoreCase)) background = true;
        }
        return new ActivationArguments(urls, ShowPopup: urls.Count == 0 && !background, Background: background);
    }
}

/// <summary>
/// Single-instance guard + IPC (spec §5):
///  * a per-session mutex (Local\FineTune.SingleInstance) decides the primary instance;
///  * secondary launches forward their arguments over the named pipe "FineTune.SingleInstance.&lt;user&gt;"
///    (PipeOptions.CurrentUserOnly) and exit;
///  * the primary raises <see cref="ActivationReceived"/> (background thread — marshal to the UI thread);
///  * <see cref="RegisterUrlProtocol"/> writes HKCU\Software\Classes\finetune so finetune:// URLs launch FineTune.exe "%1".
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    public const string MutexName = @"Local\FineTune.SingleInstance";
    public const string PipeBaseName = "FineTune.SingleInstance";
    public const string ProtocolKeyPath = @"Software\Classes\" + UrlHandler.Scheme;
    private const int MaxMessageBytes = 64 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    private Mutex? _mutex;
    private bool _ownsMutex;
    private CancellationTokenSource? _serverCts;
    private Task? _serverTask;
    private bool _disposed;

    public SingleInstanceService()
    {
        PipeName = PipeBaseName + "." + SanitizePipeComponent(Environment.UserDomainName + "_" + Environment.UserName);
    }

    public string PipeName { get; }

    public bool IsPrimaryInstance => _ownsMutex;

    /// <summary>Arguments forwarded by a secondary instance. Raised on a thread-pool thread.</summary>
    public event EventHandler<ActivationArguments>? ActivationReceived;

    /// <summary>Raised when the IPC server hits an unexpected error (diagnostics).</summary>
    public event EventHandler<string>? ServerError;

    /// <summary>
    /// Claims the primary-instance role. Returns false when another instance is running; in that case
    /// <paramref name="args"/> were forwarded to it and the caller must exit.
    /// </summary>
    public bool TryClaim(string[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ownsMutex) return true;
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                // The previous primary may have exited without releasing (abandoned mutex).
                _ownsMutex = _mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                _ownsMutex = true;
            }
        }
        else
        {
            _ownsMutex = true;
        }

        if (_ownsMutex) return true;

        _mutex.Dispose();
        _mutex = null;
        Forward(args);
        return false;
    }

    /// <summary>Sends arguments to the primary instance. Returns false when it could not be reached.</summary>
    public bool Forward(string[] args)
    {
        var activation = ActivationArguments.Parse(args);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new ForwardMessage { Args = args ?? Array.Empty<string>() });
        if (payload.Length > MaxMessageBytes) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect((int)ConnectTimeout.TotalMilliseconds);
                client.Write(payload, 0, payload.Length);
                client.Flush();
                client.WaitForPipeDrain();
                if (!activation.Background) AllowPrimaryToTakeFocus();
                return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(150);
            }
        }
        return false;
    }

    /// <summary>Starts the pipe server (primary instance only).</summary>
    public void StartServer()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_ownsMutex) throw new InvalidOperationException("Only the primary instance can host the activation server.");
        if (_serverTask is not null) return;
        _serverCts = new CancellationTokenSource();
        var token = _serverCts.Token;
        _serverTask = Task.Run(() => ServerLoopAsync(token), token);
    }

    /// <summary>Registers the finetune:// URI scheme for the current user (idempotent; refreshes the exe path).</summary>
    public bool RegisterUrlProtocol(string? executablePath = null)
    {
        string exe = executablePath ?? Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FineTune.exe");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(ProtocolKeyPath, writable: true);
            if (key is null) return false;
            key.SetValue(string.Empty, "URL:FineTune Protocol", RegistryValueKind.String);
            key.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);
            using (var icon = key.CreateSubKey("DefaultIcon", writable: true))
            {
                icon?.SetValue(string.Empty, Win32.Quote(exe) + ",0", RegistryValueKind.String);
            }
            using (var command = key.CreateSubKey(@"shell\open\command", writable: true))
            {
                command?.SetValue(string.Empty, Win32.Quote(exe) + " \"%1\"", RegistryValueKind.String);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            ServerError?.Invoke(this, "Could not register finetune:// URLs: " + ex.Message);
            return false;
        }
    }

    /// <summary>Removes the finetune:// registration (uninstall path).</summary>
    public static bool UnregisterUrlProtocol()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(ProtocolKeyPath, throwOnMissingSubKey: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _serverCts?.Cancel();
        try
        {
            _serverTask?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // Cancellation of the accept loop.
        }
        _serverCts?.Dispose();
        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); }
                catch (ApplicationException) { /* not owned by this thread */ }
            }
            _mutex.Dispose();
            _mutex = null;
        }
        _ownsMutex = false;
    }

    private async Task ServerLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(PipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                var pipe = server;
                server = null;
                _ = Task.Run(() => HandleClientAsync(pipe, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ServerError?.Invoke(this, "Activation pipe error: " + ex.Message);
                try { await Task.Delay(500, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        try
        {
            using (pipe)
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[4096];
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                int read;
                while ((read = await pipe.ReadAsync(chunk.AsMemory(0, chunk.Length), timeout.Token).ConfigureAwait(false)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > MaxMessageBytes) return;
                }
                var message = JsonSerializer.Deserialize<ForwardMessage>(Encoding.UTF8.GetString(buffer.ToArray()));
                if (message?.Args is null) return;
                ActivationReceived?.Invoke(this, ActivationArguments.Parse(message.Args));
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException)
        {
            if (!token.IsCancellationRequested) ServerError?.Invoke(this, "Activation message rejected: " + ex.Message);
        }
    }

    /// <summary>Lets the primary instance call SetForegroundWindow for the popup it is about to show.</summary>
    private static void AllowPrimaryToTakeFocus() => Win32.AllowSetForegroundWindow(Win32.ASFW_ANY);

    private static string SanitizePipeComponent(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_');
        return sb.ToString();
    }

    private sealed class ForwardMessage
    {
        public string[] Args { get; set; } = Array.Empty<string>();
    }
}
