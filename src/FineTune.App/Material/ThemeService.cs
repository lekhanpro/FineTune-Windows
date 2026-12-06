// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material.ColorScience;
using FineTune.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace FineTune.Material;

/// <summary>Why <see cref="ThemeService.ThemeChanged"/> fired.</summary>
public enum ThemeChangeReason
{
    Started,
    Seed,
    WindowsAccent,
    Variant,
    Contrast,
    Mode,
    HighContrast,
    Animations,
}

/// <summary>Arguments of <see cref="ThemeService.ThemeChanged"/>.</summary>
public sealed class ThemeChangedEventArgs : EventArgs
{
    public ThemeChangedEventArgs(ThemeChangeReason reason) => Reason = reason;

    public ThemeChangeReason Reason { get; }
}

/// <summary>A seed swatch for Settings → Appearance → Color.</summary>
public sealed record SeedSwatch(string Name, uint Rgb, Color Color);

/// <summary>
/// Material 3 theme engine for the app: derives light and dark <see cref="MaterialScheme"/>s from a seed (the Windows
/// accent colour or a user-chosen colour), writes them into the <c>M3*</c> brushes of <c>MaterialResources.xaml</c>
/// (mutated in place, so every <c>{ThemeResource}</c> consumer updates live), applies Light / Dark / System to the
/// attached window roots and publishes <see cref="ThemeChanged"/>. UI-thread only (except the constructor).
/// </summary>
public sealed class ThemeService
{
    public const string LightKey = "Light";
    public const string DarkKey = "Dark";
    public const string HighContrastKey = "HighContrast";

    private static readonly string[] HighContrastSemanticKeys = SemanticColors.Keys.ToArray();

    private readonly List<WeakReference<FrameworkElement>> _roots = new();
    private ResourceDictionary? _palette;
    private DispatcherQueue? _dispatcher;
    private UISettings? _uiSettings;
    private AccessibilitySettings? _accessibility;
    private bool _started;

    private ThemeService()
    {
        WindowsAccentArgb = SeedPresets.Baseline;
        Rebuild();
    }

    /// <summary>The app-wide instance.</summary>
    public static ThemeService Current { get; } = new();

    /// <summary>Seed swatches offered next to "Windows accent" (from <see cref="AppSettings.SeedColorSwatches"/>).</summary>
    public static IReadOnlyList<SeedSwatch> Swatches { get; } = BuildSwatches();

    /// <summary>Windows accent colour (0xAARRGGBB), or the Material baseline when unavailable.</summary>
    public uint WindowsAccentArgb { get; private set; }

    /// <summary>User-chosen seed (0xAARRGGBB) or null when following the Windows accent.</summary>
    public uint? CustomSeedArgb { get; private set; }

    /// <summary>Effective seed.</summary>
    public uint SeedArgb => CustomSeedArgb ?? WindowsAccentArgb;

    public SchemeVariant Variant { get; private set; } = SchemeVariant.TonalSpot;

    public AppearanceMode Mode { get; private set; } = AppearanceMode.System;

    /// <summary>−1 … 1; 0 = standard.</summary>
    public double ContrastLevel { get; private set; }

    public MaterialScheme LightScheme { get; private set; } = null!;

    public MaterialScheme DarkScheme { get; private set; } = null!;

    public SemanticColors LightSemantic { get; private set; } = null!;

    public SemanticColors DarkSemantic { get; private set; } = null!;

    /// <summary>Windows "Animation effects" (Settings → Accessibility → Visual effects).</summary>
    public bool AnimationsEnabled { get; private set; } = true;

    /// <summary>A Windows contrast theme is active; controls use system colours.</summary>
    public bool IsHighContrast { get; private set; }

    /// <summary><see cref="ElementTheme"/> that corresponds to <see cref="Mode"/>.</summary>
    public ElementTheme RequestedElementTheme => Mode switch
    {
        AppearanceMode.Light => ElementTheme.Light,
        AppearanceMode.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>The dictionary holding the <c>Light</c> / <c>Dark</c> / <c>HighContrast</c> M3 brushes.</summary>
    public ResourceDictionary Palette => _palette ??= CreatePaletteDictionary();

    /// <summary>Raised on the UI thread after the colours, mode, contrast or animation preference changed.</summary>
    public event EventHandler<ThemeChangedEventArgs>? ThemeChanged;

    /// <summary>
    /// Adopts the M3 colour dictionaries merged into <paramref name="appResources"/> (from <c>MaterialResources.xaml</c>),
    /// or merges a code-built one, then tracks the Windows accent, contrast theme and animation setting.
    /// </summary>
    public void Start(ResourceDictionary appResources, DispatcherQueue dispatcher)
    {
        ArgumentNullException.ThrowIfNull(appResources);
        ArgumentNullException.ThrowIfNull(dispatcher);
        Stop();
        _dispatcher = dispatcher;
        _palette = FindPaletteDictionary(appResources);
        if (_palette is null)
        {
            _palette = CreatePaletteDictionary();
            appResources.MergedDictionaries.Add(_palette);
        }

        try
        {
            _uiSettings = new UISettings();
            _uiSettings.ColorValuesChanged += OnColorValuesChanged;
            _uiSettings.AnimationsEnabledChanged += OnAnimationsEnabledChanged;
            AnimationsEnabled = _uiSettings.AnimationsEnabled;
            WindowsAccentArgb = ToArgb(_uiSettings.GetColorValue(UIColorType.Accent));
        }
        catch (Exception)
        {
            _uiSettings = null; // restricted session: baseline seed, animations on.
        }
        try
        {
            _accessibility = new AccessibilitySettings();
            _accessibility.HighContrastChanged += OnHighContrastChanged;
            IsHighContrast = _accessibility.HighContrast;
        }
        catch (Exception)
        {
            _accessibility = null;
        }

        _started = true;
        M3Motion.AnimationsEnabled = AnimationsEnabled;
        Rebuild();
        WritePalette(forceRefresh: false);
        Raise(ThemeChangeReason.Started);
    }

    /// <summary>Stops listening to system changes (the resources keep their last colours).</summary>
    public void Stop()
    {
        if (_uiSettings is not null)
        {
            _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
            _uiSettings.AnimationsEnabledChanged -= OnAnimationsEnabledChanged;
            _uiSettings = null;
        }
        if (_accessibility is not null)
        {
            _accessibility.HighContrastChanged -= OnHighContrastChanged;
            _accessibility = null;
        }
        _started = false;
        _dispatcher = null;
    }

    /// <summary>Applies <see cref="AppSettings.SeedColorRgb"/> and <see cref="AppSettings.Appearance"/>.</summary>
    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SetCustomSeed(settings.SeedColorRgb);
        SetMode(settings.Appearance);
    }

    /// <summary>Sets the user seed (0xRRGGBB or 0xAARRGGBB; alpha ignored). Null follows the Windows accent.</summary>
    public void SetCustomSeed(uint? rgbOrArgb)
    {
        uint? next = rgbOrArgb is { } v ? ColorUtils.Opaque(v) : null;
        if (next == CustomSeedArgb) return;
        CustomSeedArgb = next;
        Recolor(ThemeChangeReason.Seed);
    }

    public void SetVariant(SchemeVariant variant)
    {
        if (variant == Variant) return;
        Variant = variant;
        Recolor(ThemeChangeReason.Variant);
    }

    public void SetContrast(double level)
    {
        level = Math.Clamp(level, -1.0, 1.0);
        if (Math.Abs(level - ContrastLevel) < 1e-9) return;
        ContrastLevel = level;
        Recolor(ThemeChangeReason.Contrast);
    }

    public void SetMode(AppearanceMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        ApplyModeToRoots();
        Raise(ThemeChangeReason.Mode);
    }

    /// <summary>Makes <paramref name="root"/> follow <see cref="Mode"/> (weak reference; call once per window).</summary>
    public void Attach(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        Prune();
        if (_roots.Any(w => w.TryGetTarget(out var r) && ReferenceEquals(r, root))) return;
        _roots.Add(new WeakReference<FrameworkElement>(root));
        root.RequestedTheme = RequestedElementTheme;
    }

    public void Detach(FrameworkElement root)
    {
        _roots.RemoveAll(w => !w.TryGetTarget(out var r) || ReferenceEquals(r, root));
    }

    /// <summary>Resolved scheme for light or dark.</summary>
    public MaterialScheme SchemeFor(bool dark) => dark ? DarkScheme : LightScheme;

    /// <summary>Resolved scheme matching <paramref name="element"/>'s <see cref="FrameworkElement.ActualTheme"/>.</summary>
    public MaterialScheme SchemeFor(FrameworkElement element) => SchemeFor(IsDark(element));

    public static bool IsDark(FrameworkElement element) => element.ActualTheme == ElementTheme.Dark;

    /// <summary>Colour of <paramref name="role"/> (ignores high contrast).</summary>
    public Color GetColor(MaterialColorRole role, bool dark) => ToColor(SchemeFor(dark)[role]);

    /// <summary>Colour of a semantic key ("M3VuGreen" …).</summary>
    public Color GetColor(string semanticKey, bool dark)
        => (dark ? DarkSemantic : LightSemantic).ToKeyMap().TryGetValue(semanticKey, out uint argb) ? ToColor(argb) : default;

    /// <summary>The live, shared brush of <paramref name="role"/> for <paramref name="forElement"/>'s theme.</summary>
    public SolidColorBrush GetBrush(MaterialColorRole role, FrameworkElement forElement)
        => GetBrush(MaterialScheme.BrushKey(role), forElement);

    /// <summary>The live, shared brush of a resource key ("M3Primary", "M3VuGreen" …) for <paramref name="forElement"/>'s theme.</summary>
    public SolidColorBrush GetBrush(string key, FrameworkElement forElement)
    {
        ArgumentNullException.ThrowIfNull(forElement);
        string theme = IsHighContrast ? HighContrastKey : IsDark(forElement) ? DarkKey : LightKey;
        if (Palette.ThemeDictionaries.TryGetValue(theme, out object? dict) &&
            dict is ResourceDictionary themed && themed.TryGetValue(key, out object? value) && value is SolidColorBrush brush)
        {
            return brush;
        }
        // Unknown key or partial dictionary: build a detached brush so callers never get null.
        bool dark = IsDark(forElement);
        Color color = Enum.TryParse(key.StartsWith("M3", StringComparison.Ordinal) ? key[2..] : key, out MaterialColorRole role)
            ? GetColor(role, dark)
            : GetColor(key, dark);
        return new SolidColorBrush(color);
    }

    /// <summary>Re-reads the Windows accent (normally automatic).</summary>
    public void RefreshWindowsAccent()
    {
        if (_uiSettings is null) return;
        try
        {
            uint accent = ToArgb(_uiSettings.GetColorValue(UIColorType.Accent));
            if (accent == WindowsAccentArgb) return;
            WindowsAccentArgb = accent;
        }
        catch (Exception)
        {
            return;
        }
        if (CustomSeedArgb is null) Recolor(ThemeChangeReason.WindowsAccent);
    }

    public static Color ToColor(uint argb) => Color.FromArgb(
        (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static uint ToArgb(Color color) => ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;

    private void Recolor(ThemeChangeReason reason)
    {
        Rebuild();
        WritePalette(forceRefresh: true);
        Raise(reason);
    }

    private void Rebuild()
    {
        uint seed = SeedArgb;
        LightScheme = MaterialScheme.Create(seed, Variant, isDark: false, ContrastLevel);
        DarkScheme = MaterialScheme.Create(seed, Variant, isDark: true, ContrastLevel);
        LightSemantic = SemanticColors.Create(seed, isDark: false, Variant);
        DarkSemantic = SemanticColors.Create(seed, isDark: true, Variant);
    }

    private void WritePalette(bool forceRefresh)
    {
        ResourceDictionary palette = Palette;
        WriteTheme(palette, LightKey, LightScheme, LightSemantic);
        WriteTheme(palette, DarkKey, DarkScheme, DarkSemantic);
        if (forceRefresh) ForceThemeResourceRefresh();
    }

    private static void WriteTheme(ResourceDictionary palette, string themeKey, MaterialScheme scheme, SemanticColors semantic)
    {
        if (!palette.ThemeDictionaries.TryGetValue(themeKey, out object? existing) || existing is not ResourceDictionary dict)
        {
            dict = new ResourceDictionary();
            palette.ThemeDictionaries[themeKey] = dict;
        }
        foreach (MaterialColorRole role in MaterialScheme.AllRoles)
        {
            Color color = ToColor(scheme[role]);
            SetBrush(dict, MaterialScheme.BrushKey(role), color);
            dict[MaterialScheme.ColorKey(role)] = color;
        }
        foreach (var (key, argb) in semantic.ToKeyMap())
        {
            Color color = ToColor(argb);
            SetBrush(dict, key, color);
            dict[key + "Color"] = color;
        }
    }

    private static void SetBrush(ResourceDictionary dict, string key, Color color)
    {
        if (dict.TryGetValue(key, out object? value) && value is SolidColorBrush brush) brush.Color = color;
        else dict[key] = new SolidColorBrush(color);
    }

    /// <summary>Flipping RequestedTheme makes XAML re-resolve every {ThemeResource} (covers Color resources too).</summary>
    private void ForceThemeResourceRefresh()
    {
        foreach (FrameworkElement root in LiveRoots())
        {
            ElementTheme wanted = RequestedElementTheme;
            ElementTheme actual = root.ActualTheme;
            root.RequestedTheme = actual == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            root.RequestedTheme = wanted;
        }
    }

    private void ApplyModeToRoots()
    {
        foreach (FrameworkElement root in LiveRoots()) root.RequestedTheme = RequestedElementTheme;
    }

    private IEnumerable<FrameworkElement> LiveRoots()
    {
        Prune();
        foreach (var weak in _roots.ToArray())
        {
            if (weak.TryGetTarget(out var root)) yield return root;
        }
    }

    private void Prune() => _roots.RemoveAll(w => !w.TryGetTarget(out _));

    private void Raise(ThemeChangeReason reason) => ThemeChanged?.Invoke(this, new ThemeChangedEventArgs(reason));

    private void OnColorValuesChanged(UISettings sender, object args)
        => _dispatcher?.TryEnqueue(DispatcherQueuePriority.Normal, RefreshWindowsAccent);

    private void OnAnimationsEnabledChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args)
        => _dispatcher?.TryEnqueue(DispatcherQueuePriority.Normal, () =>
        {
            bool enabled;
            try
            {
                enabled = _uiSettings?.AnimationsEnabled ?? true;
            }
            catch (Exception)
            {
                enabled = true;
            }
            if (enabled == AnimationsEnabled) return;
            AnimationsEnabled = enabled;
            M3Motion.AnimationsEnabled = enabled;
            Raise(ThemeChangeReason.Animations);
        });

    private void OnHighContrastChanged(AccessibilitySettings sender, object args)
        => _dispatcher?.TryEnqueue(DispatcherQueuePriority.Normal, () =>
        {
            bool hc;
            try
            {
                hc = _accessibility?.HighContrast ?? false;
            }
            catch (Exception)
            {
                hc = false;
            }
            if (hc == IsHighContrast) return;
            IsHighContrast = hc;
            RefreshCodeHighContrast();
            Raise(ThemeChangeReason.HighContrast);
        });

    private static ResourceDictionary? FindPaletteDictionary(ResourceDictionary dictionary)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(LightKey, out object? light) &&
            light is ResourceDictionary lightDict && lightDict.ContainsKey(MaterialScheme.BrushKey(MaterialColorRole.Primary)))
        {
            return dictionary;
        }
        foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
        {
            ResourceDictionary? found = FindPaletteDictionary(merged);
            if (found is not null) return found;
        }
        return null;
    }

    private ResourceDictionary CreatePaletteDictionary()
    {
        var palette = new ResourceDictionary();
        palette.ThemeDictionaries[LightKey] = new ResourceDictionary();
        palette.ThemeDictionaries[DarkKey] = new ResourceDictionary();
        palette.ThemeDictionaries[HighContrastKey] = BuildHighContrastDictionary();
        WriteTheme(palette, LightKey, LightScheme, LightSemantic);
        WriteTheme(palette, DarkKey, DarkScheme, DarkSemantic);
        return palette;
    }

    private void RefreshCodeHighContrast()
    {
        // Only the code-built dictionary is ours to rewrite; the XAML one binds to SystemColor* theme resources.
        if (_palette is null || !_palette.ThemeDictionaries.TryGetValue(HighContrastKey, out object? hc) || hc is not ResourceDictionary dict) return;
        if (!dict.ContainsKey("M3CodeBuiltMarker")) return;
        ResourceDictionary fresh = BuildHighContrastDictionary();
        foreach (var pair in fresh)
        {
            if (pair.Value is SolidColorBrush b) SetBrush(dict, (string)pair.Key, b.Color);
        }
    }

    /// <summary>Maps roles onto the Windows contrast-theme colours.</summary>
    private static ResourceDictionary BuildHighContrastDictionary()
    {
        Color window = Colors(UIElementType.Window, Microsoft.UI.Colors.Black);
        Color windowText = Colors(UIElementType.WindowText, Microsoft.UI.Colors.White);
        Color highlight = Colors(UIElementType.Highlight, Microsoft.UI.Colors.Cyan);
        Color highlightText = Colors(UIElementType.HighlightText, Microsoft.UI.Colors.Black);
        Color buttonFace = Colors(UIElementType.ButtonFace, Microsoft.UI.Colors.Black);
        Color buttonText = Colors(UIElementType.ButtonText, Microsoft.UI.Colors.White);
        Color grayText = Colors(UIElementType.GrayText, Microsoft.UI.Colors.Gray);
        Color hotlight = Colors(UIElementType.Hotlight, Microsoft.UI.Colors.Yellow);

        var dict = new ResourceDictionary { ["M3CodeBuiltMarker"] = true };
        foreach (MaterialColorRole role in MaterialScheme.AllRoles)
        {
            string name = role.ToString();
            Color c = name switch
            {
                _ when name.StartsWith("On", StringComparison.Ordinal) && (name.Contains("Primary", StringComparison.Ordinal)
                    || name.Contains("Secondary", StringComparison.Ordinal) || name.Contains("Tertiary", StringComparison.Ordinal)
                    || name.Contains("Error", StringComparison.Ordinal)) => name.Contains("Container", StringComparison.Ordinal) ? buttonText : highlightText,
                _ when name.Contains("Container", StringComparison.Ordinal) && !name.StartsWith("Surface", StringComparison.Ordinal) => buttonFace,
                "Primary" or "Secondary" or "Tertiary" or "Error" or "SurfaceTint" or "InversePrimary" => highlight,
                "PrimaryFixed" or "PrimaryFixedDim" or "SecondaryFixed" or "SecondaryFixedDim" or "TertiaryFixed" or "TertiaryFixedDim" => buttonFace,
                "OnSurface" or "OnBackground" or "Outline" or "InverseSurface" => windowText,
                "OnSurfaceVariant" or "OutlineVariant" => grayText,
                "InverseOnSurface" => window,
                "Shadow" or "Scrim" => Microsoft.UI.Colors.Black,
                _ => window, // surfaces
            };
            dict[MaterialScheme.BrushKey(role)] = new SolidColorBrush(c);
            dict[MaterialScheme.ColorKey(role)] = c;
        }
        foreach (string key in HighContrastSemanticKeys)
        {
            Color c = key switch
            {
                "M3VuUnlit" => grayText,
                _ when key.StartsWith("M3On", StringComparison.Ordinal) => highlightText,
                _ when key.Contains("Container", StringComparison.Ordinal) => buttonFace,
                "M3VuRed" or "M3Warning" => hotlight,
                _ => highlight,
            };
            dict[key] = new SolidColorBrush(c);
            dict[key + "Color"] = c;
        }
        return dict;
    }

    private static Color Colors(UIElementType type, Color fallback)
    {
        try
        {
            return new UISettings().UIElementColor(type);
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static IReadOnlyList<SeedSwatch> BuildSwatches()
    {
        var names = new Dictionary<uint, string>();
        foreach (var (name, argb) in SeedPresets.All) names[argb & 0xFFFFFF] = name;
        var list = new List<SeedSwatch>();
        foreach (string hex in AppSettings.SeedColorSwatches)
        {
            if (!ColorUtils.TryParseHex(hex, out uint argb)) continue;
            uint rgb = argb & 0xFFFFFF;
            list.Add(new SeedSwatch(names.TryGetValue(rgb, out string? n) ? n : hex, rgb, ToColor(ColorUtils.Opaque(rgb))));
        }
        return list;
    }

    /// <summary>True once <see cref="Start"/> ran.</summary>
    public bool IsStarted => _started;
}
