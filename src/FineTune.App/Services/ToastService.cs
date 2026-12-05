// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace FineTune.Services;

/// <summary>
/// Windows toast notifications through the Windows App SDK <see cref="AppNotificationManager"/> (unpackaged
/// registration). Used for device-disconnect alerts (spec §4). Failures (e.g. notifications disabled by policy)
/// are reported through <see cref="Failed"/> and never throw.
/// </summary>
public sealed class ToastService : INotificationService, IDisposable
{
    private const string ActionKey = "action";
    private const string OpenPopupAction = "openPopup";

    private bool _registered;
    private bool _disposed;

    /// <summary>The user clicked a toast (show the tray popup). Raised on a background thread.</summary>
    public event EventHandler? ActivationRequested;

    public event EventHandler<string>? Failed;

    public bool IsRegistered => _registered;

    /// <summary>Registers the app for notifications. Call once on startup (before showing any toast).</summary>
    public bool Register()
    {
        if (_registered) return true;
        try
        {
            var manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnNotificationInvoked;
            manager.Register();
            _registered = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            Failed?.Invoke(this, "Toast registration failed: " + ex.Message);
            _registered = false;
        }
        return _registered;
    }

    public void ShowDeviceDisconnected(DeviceDisconnectedEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string title = $"{args.DeviceName} disconnected";
        string body;
        if (args.FallbackDeviceName is not null)
        {
            body = $"Switched to {args.FallbackDeviceName}";
            if (args.AffectedAppCount > 0) body += $" · {args.AffectedAppCount} app{(args.AffectedAppCount == 1 ? string.Empty : "s")} moved";
        }
        else
        {
            body = args.AffectedAppCount > 0
                ? $"No other output device available · {args.AffectedAppCount} app{(args.AffectedAppCount == 1 ? string.Empty : "s")} affected"
                : "No other output device available";
        }
        Show(title, body);
    }

    public void Show(string title, string message)
    {
        if (_disposed) return;
        if (!_registered && !Register()) return;
        try
        {
            var notification = new AppNotificationBuilder()
                .AddArgument(ActionKey, OpenPopupAction)
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            notification.ExpiresOnReboot = true;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            Failed?.Invoke(this, "Toast failed: " + ex.Message);
        }
    }

    /// <summary>Removes all FineTune toasts from Action Center.</summary>
    public async Task ClearAllAsync()
    {
        if (!_registered) return;
        try
        {
            await AppNotificationManager.Default.RemoveAllAsync();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Failed?.Invoke(this, "Clearing toasts failed: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_registered) return;
        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // Shutting down: nothing to report to.
        }
        _registered = false;
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        if (args.Arguments.TryGetValue(ActionKey, out var action) && action == OpenPopupAction)
        {
            ActivationRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
