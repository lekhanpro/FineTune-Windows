// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using FineTune.Models;

namespace FineTune.Services;

public enum UrlCommandKind
{
    /// <summary>finetune://set-volumes?app=&lt;id&gt;&amp;volume=&lt;0-100&gt;[&amp;app=…&amp;volume=…]</summary>
    SetVolumes,
    /// <summary>finetune://step-volume?app=&lt;id&gt;&amp;direction=&lt;up|down|+|-&gt; (5 % slider step)</summary>
    StepVolume,
    /// <summary>finetune://set-mute?app=&lt;id&gt;&amp;muted=&lt;true|false|1|0|yes|no&gt;</summary>
    SetMute,
    /// <summary>finetune://toggle-mute?app=&lt;id&gt;</summary>
    ToggleMute,
    /// <summary>finetune://set-device?app=&lt;id&gt;&amp;device=&lt;deviceUID&gt;</summary>
    SetDevice,
    /// <summary>finetune://reset[?app=&lt;id&gt;] — 100 % and unmuted.</summary>
    Reset,
    /// <summary>finetune://scene?name=&lt;scene name&gt; (alias apply-scene) — recalls a saved scene.</summary>
    ApplyScene,
}

public sealed record UrlAppVolume(string AppId, double Percent);

/// <summary>A parsed finetune:// command. Fields not relevant to <see cref="Kind"/> are empty / null.</summary>
public sealed record UrlCommand(
    UrlCommandKind Kind,
    IReadOnlyList<string> AppIds,
    IReadOnlyList<UrlAppVolume> Volumes,
    int Direction,
    bool? Muted,
    string? Device,
    IReadOnlyList<string> Warnings)
{
    /// <summary><see cref="UrlCommandKind.ApplyScene"/>: the requested scene name (percent-decoded, trimmed).</summary>
    public string? SceneName { get; init; }
}

public sealed record UrlHandleResult(bool Success, UrlCommand? Command, IReadOnlyList<string> AffectedAppIds, IReadOnlyList<string> Errors)
{
    public static UrlHandleResult Fail(string error, UrlCommand? command = null)
        => new(false, command, Array.Empty<string>(), new[] { error });
}

/// <summary>
/// Parses and executes finetune:// URLs (spec §5). Commands and parameter names are case-insensitive; app ids are
/// resolved case-insensitively through <see cref="IAppVolumeController.ResolveAppId"/> and work for inactive apps.
/// '+' is NOT decoded as a space (so direction=+ works); percent-escapes are decoded.
/// Call <see cref="Handle"/> on the UI thread.
/// </summary>
public sealed class UrlHandler
{
    public const string Scheme = "finetune";

    private readonly IAppVolumeController _controller;
    private readonly ISceneController? _scenes;

    public UrlHandler(IAppVolumeController controller, ISceneController? scenes = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _scenes = scenes;
    }

    public static bool IsFineTuneUrl(string? text)
        => !string.IsNullOrWhiteSpace(text) && text.TrimStart().StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase);

    public UrlHandleResult Handle(string url)
    {
        if (!TryParse(url, out var command, out var error) || command is null)
        {
            return UrlHandleResult.Fail(error ?? "Invalid URL");
        }
        return Execute(command);
    }

    public UrlHandleResult Execute(UrlCommand command)
    {
        var affected = new List<string>();
        var errors = new List<string>(command.Warnings);
        switch (command.Kind)
        {
            case UrlCommandKind.SetVolumes:
                foreach (var pair in command.Volumes)
                {
                    string id = _controller.ResolveAppId(pair.AppId);
                    if (id.Length == 0) { errors.Add($"Invalid app '{pair.AppId}'"); continue; }
                    _controller.SetAppVolume(id, VolumeMapping.FromPercent(pair.Percent));
                    affected.Add(id);
                }
                break;

            case UrlCommandKind.StepVolume:
                foreach (var app in command.AppIds)
                {
                    string id = _controller.ResolveAppId(app);
                    if (id.Length == 0) continue;
                    var state = _controller.GetAppVolumeState(id);
                    var next = state.SteppedLinear(command.Direction, VolumeMapping.UrlStep);
                    _controller.SetAppVolume(id, next.Volume);
                    affected.Add(id);
                }
                break;

            case UrlCommandKind.SetMute:
                foreach (var app in command.AppIds)
                {
                    string id = _controller.ResolveAppId(app);
                    if (id.Length == 0) continue;
                    _controller.SetAppMuted(id, command.Muted ?? true);
                    affected.Add(id);
                }
                break;

            case UrlCommandKind.ToggleMute:
                foreach (var app in command.AppIds)
                {
                    string id = _controller.ResolveAppId(app);
                    if (id.Length == 0) continue;
                    _controller.SetAppMuted(id, !_controller.GetAppVolumeState(id).Muted);
                    affected.Add(id);
                }
                break;

            case UrlCommandKind.SetDevice:
                foreach (var app in command.AppIds)
                {
                    string id = _controller.ResolveAppId(app);
                    if (id.Length == 0) continue;
                    if (_controller.TrySetAppOutputDevice(id, command.Device ?? string.Empty)) affected.Add(id);
                    else errors.Add($"Unknown output device '{command.Device}'");
                }
                break;

            case UrlCommandKind.ApplyScene:
            {
                string name = command.SceneName ?? string.Empty;
                if (_scenes is null) errors.Add("Scenes are not available");
                else if (_scenes.TryApplySceneByName(name)
                    || (name.Contains('+') && _scenes.TryApplySceneByName(name.Replace('+', ' '))))
                {
                    // '+' is kept literally by the parser; form-encoded spaces are accepted as a fallback.
                    return new UrlHandleResult(true, command, Array.Empty<string>(), errors);
                }
                else errors.Add($"Unknown scene '{name}'");
                return new UrlHandleResult(false, command, Array.Empty<string>(), errors);
            }

            case UrlCommandKind.Reset:
            {
                IEnumerable<string> targets = command.AppIds.Count > 0
                    ? command.AppIds.Select(_controller.ResolveAppId)
                    : _controller.KnownAppIds.ToList();
                foreach (var id in targets)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    _controller.SetAppVolume(id, 1.0);
                    _controller.SetAppMuted(id, false);
                    affected.Add(id);
                }
                break;
            }
        }

        bool success = affected.Count > 0 || (command.Kind == UrlCommandKind.Reset && command.AppIds.Count == 0);
        return new UrlHandleResult(success, command, affected, errors);
    }

    /// <summary>Parses a finetune:// URL without side effects.</summary>
    public static bool TryParse(string? url, out UrlCommand? command, out string? error)
    {
        command = null;
        error = null;
        if (!IsFineTuneUrl(url))
        {
            error = "Not a finetune:// URL";
            return false;
        }

        string rest = url!.Trim()[(Scheme.Length + 1)..];
        rest = rest.TrimStart('/');
        int fragment = rest.IndexOf('#');
        if (fragment >= 0) rest = rest[..fragment];
        int q = rest.IndexOf('?');
        string verb = (q >= 0 ? rest[..q] : rest).Trim('/').Trim();
        string query = q >= 0 ? rest[(q + 1)..] : string.Empty;
        verb = Unescape(verb).ToLowerInvariant();

        var parameters = ParseQuery(query);
        var warnings = new List<string>();
        var apps = Values(parameters, "app").Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList();

        switch (verb)
        {
            case "set-volumes":
            case "set-volume":
            {
                var volumes = Values(parameters, "volume");
                var allApps = Values(parameters, "app");
                int n = Math.Min(allApps.Count, volumes.Count);
                if (allApps.Count != volumes.Count) warnings.Add($"Mismatched app/volume counts ({allApps.Count} apps, {volumes.Count} volumes); extra values ignored");
                var pairs = new List<UrlAppVolume>();
                for (int i = 0; i < n; i++)
                {
                    string app = allApps[i].Trim();
                    if (app.Length == 0) { warnings.Add($"Empty app at position {i + 1}"); continue; }
                    if (!TryParsePercent(volumes[i], out double pct)) { warnings.Add($"Invalid volume '{volumes[i]}' for '{app}'"); continue; }
                    pairs.Add(new UrlAppVolume(app, pct));
                }
                if (pairs.Count == 0)
                {
                    error = "set-volumes requires at least one valid app/volume pair";
                    return false;
                }
                command = new UrlCommand(UrlCommandKind.SetVolumes, pairs.Select(p => p.AppId).ToList(), pairs, 0, null, null, warnings);
                return true;
            }

            case "step-volume":
            {
                if (apps.Count == 0) { error = "step-volume requires app"; return false; }
                string dir = First(parameters, "direction") ?? string.Empty;
                if (!TryParseDirection(dir, out int direction)) { error = $"Invalid direction '{dir}'"; return false; }
                command = new UrlCommand(UrlCommandKind.StepVolume, apps, Array.Empty<UrlAppVolume>(), direction, null, null, warnings);
                return true;
            }

            case "set-mute":
            {
                if (apps.Count == 0) { error = "set-mute requires app"; return false; }
                string raw = First(parameters, "muted") ?? First(parameters, "mute") ?? string.Empty;
                if (!TryParseMuted(raw, out bool muted)) { error = $"Invalid muted value '{raw}'"; return false; }
                command = new UrlCommand(UrlCommandKind.SetMute, apps, Array.Empty<UrlAppVolume>(), 0, muted, null, warnings);
                return true;
            }

            case "toggle-mute":
            {
                if (apps.Count == 0) { error = "toggle-mute requires app"; return false; }
                command = new UrlCommand(UrlCommandKind.ToggleMute, apps, Array.Empty<UrlAppVolume>(), 0, null, null, warnings);
                return true;
            }

            case "set-device":
            {
                if (apps.Count == 0) { error = "set-device requires app"; return false; }
                string? device = First(parameters, "device");
                if (device is null) { error = "set-device requires device"; return false; }
                command = new UrlCommand(UrlCommandKind.SetDevice, apps, Array.Empty<UrlAppVolume>(), 0, null, device.Trim(), warnings);
                return true;
            }

            case "scene":
            case "apply-scene":
            {
                string? name = First(parameters, "name") ?? First(parameters, "scene");
                if (string.IsNullOrWhiteSpace(name)) { error = "scene requires name"; return false; }
                command = new UrlCommand(UrlCommandKind.ApplyScene, Array.Empty<string>(), Array.Empty<UrlAppVolume>(), 0, null, null, warnings)
                {
                    SceneName = name.Trim(),
                };
                return true;
            }

            case "reset":
                command = new UrlCommand(UrlCommandKind.Reset, apps, Array.Empty<UrlAppVolume>(), 0, null, null, warnings);
                return true;

            default:
                error = $"Unknown command '{verb}'";
                return false;
        }
    }

    /// <summary>true|false|1|0|yes|no|on|off (case-insensitive, trimmed).</summary>
    public static bool TryParseMuted(string? value, out bool muted)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "true":
            case "1":
            case "yes":
            case "on":
                muted = true;
                return true;
            case "false":
            case "0":
            case "no":
            case "off":
                muted = false;
                return true;
            default:
                muted = false;
                return false;
        }
    }

    /// <summary>up|down|+|-|increase|decrease|inc|dec → +1 / -1.</summary>
    public static bool TryParseDirection(string? value, out int direction)
    {
        string v = (value ?? string.Empty).ToLowerInvariant();
        string t = v.Trim();
        switch (t)
        {
            case "up":
            case "+":
            case "increase":
            case "inc":
                direction = 1;
                return true;
            case "down":
            case "-":
            case "decrease":
            case "dec":
                direction = -1;
                return true;
        }
        // A literal '+' sent through a form encoder may arrive as a space.
        if (v.Length > 0 && t.Length == 0)
        {
            direction = 1;
            return true;
        }
        direction = 0;
        return false;
    }

    /// <summary>"50", "50.5", "50%" → clamped 0..100.</summary>
    public static bool TryParsePercent(string? value, out double percent)
    {
        string v = (value ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && double.IsFinite(p))
        {
            percent = Math.Clamp(p, 0.0, 100.0);
            return true;
        }
        percent = 0;
        return false;
    }

    /// <summary>Splits a query string into ordered key/value pairs (keys lower-cased; values percent-decoded).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ParseQuery(string? query)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrEmpty(query)) return result;
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string key = eq >= 0 ? part[..eq] : part;
            string value = eq >= 0 ? part[(eq + 1)..] : string.Empty;
            key = Unescape(key).Trim().ToLowerInvariant();
            if (key.Length == 0) continue;
            result.Add(new KeyValuePair<string, string>(key, Unescape(value)));
        }
        return result;
    }

    private static List<string> Values(IReadOnlyList<KeyValuePair<string, string>> parameters, string key)
        => parameters.Where(p => p.Key == key).Select(p => p.Value).ToList();

    private static string? First(IReadOnlyList<KeyValuePair<string, string>> parameters, string key)
    {
        foreach (var p in parameters)
        {
            if (p.Key == key) return p.Value;
        }
        return null;
    }

    private static string Unescape(string s)
    {
        try
        {
            return Uri.UnescapeDataString(s);
        }
        catch (UriFormatException)
        {
            return s;
        }
    }
}
