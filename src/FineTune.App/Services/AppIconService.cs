// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using FineTune.Interop;
using FineTune.Models;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel;

namespace FineTune.Services;

/// <summary>
/// App icons for rows (spec §6): classic apps via SHGetFileInfo on the exe (32×32 shell icon → premultiplied
/// WriteableBitmap), packaged apps via AppInfo.GetFromAppUserModelId(...).DisplayInfo.GetLogo.
/// Results are cached per app id. Call from the UI thread (bitmaps are created on the calling thread);
/// pixel extraction runs on the thread pool.
/// </summary>
public sealed class AppIconService
{
    public const int IconSize = 32;

    private readonly ConcurrentDictionary<string, Task<ImageSource?>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public Task<ImageSource?> GetIconAsync(AudioApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return GetIconAsync(app.AppId, app.ExePath);
    }

    public Task<ImageSource?> GetIconAsync(string appId, string? exePath)
    {
        if (string.IsNullOrWhiteSpace(appId)) return Task.FromResult<ImageSource?>(null);
        string key = appId + "|" + (exePath ?? string.Empty);
        var task = _cache.GetOrAdd(key, _ => LoadAsync(appId, exePath));
        if (task.IsCompleted && task.Result is null && !string.IsNullOrEmpty(exePath) && _cache.TryRemove(key, out _))
        {
            // A failed lookup is retried next time (the exe may have been unreadable while starting).
            return _cache.GetOrAdd(key, _ => LoadAsync(appId, exePath));
        }
        return task;
    }

    /// <summary>Drops cached icons (theme / DPI change).</summary>
    public void Clear() => _cache.Clear();

    private static async Task<ImageSource?> LoadAsync(string appId, string? exePath)
    {
        if (AppIdentity.IsAumid(appId))
        {
            var packaged = await LoadPackagedLogoAsync(appId);
            if (packaged is not null) return packaged;
        }

        string? path = exePath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var pixels = await Task.Run(() => ExtractPixels(path));
        if (pixels is null) return null;
        return CreateBitmap(pixels.Value.Width, pixels.Value.Height, pixels.Value.Bgra);
    }

    private static (int Width, int Height, byte[] Bgra)? ExtractPixels(string path)
    {
        IntPtr hIcon = Win32.GetFileIcon(path, large: true);
        if (hIcon == IntPtr.Zero) return null;
        try
        {
            return Win32.GetIconPixels(hIcon);
        }
        finally
        {
            Win32.DestroyIcon(hIcon);
        }
    }

    private static WriteableBitmap CreateBitmap(int width, int height, byte[] straightBgra)
    {
        var premultiplied = new byte[straightBgra.Length];
        for (int i = 0; i < straightBgra.Length; i += 4)
        {
            int a = straightBgra[i + 3];
            premultiplied[i] = (byte)(straightBgra[i] * a / 255);
            premultiplied[i + 1] = (byte)(straightBgra[i + 1] * a / 255);
            premultiplied[i + 2] = (byte)(straightBgra[i + 2] * a / 255);
            premultiplied[i + 3] = (byte)a;
        }
        var bitmap = new WriteableBitmap(width, height);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(premultiplied, 0, premultiplied.Length);
        }
        bitmap.Invalidate();
        return bitmap;
    }

    private static async Task<ImageSource?> LoadPackagedLogoAsync(string aumid)
    {
        try
        {
            var info = AppInfo.GetFromAppUserModelId(aumid);
            if (info is null) return null;
            var reference = info.DisplayInfo.GetLogo(new Windows.Foundation.Size(IconSize * 2, IconSize * 2));
            if (reference is null) return null;
            using var stream = await reference.OpenReadAsync();
            var image = new BitmapImage { DecodePixelWidth = IconSize * 2 };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or UnauthorizedAccessException or FileNotFoundException)
        {
            return null;
        }
    }
}
