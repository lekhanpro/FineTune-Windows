// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.DesignSystem;

/// <summary>
/// Material Symbols Rounded code points used by the tray popup (Material 3 Expressive redesign). Every constant is
/// present in both bundled icon fonts (<c>MaterialSymbolsRounded.ttf</c> for the outlined look and
/// <c>MaterialIconsRound-Regular.otf</c> for <c>Fill=true</c>), so <see cref="FineTune.Material.MaterialIcon"/> can show
/// it in either state. Upstream SF Symbol names are given in the comments.
/// The legacy Segoe Fluent code points (<see cref="Glyphs"/>) remain for the GDI tray icon renderer.
/// </summary>
public static class M3Glyphs
{
    // speaker / mic (speaker.fill / speaker.wave.N.fill / speaker.slash.fill / mic.fill / mic.slash.fill)
    public const string VolumeMute = "";      // volume_mute (speaker, no waves)
    public const string VolumeDown = "";      // volume_down (one wave)
    public const string VolumeUp = "";        // volume_up (waves)
    public const string VolumeOff = "";       // volume_off (slashed speaker)
    public const string Mic = "";
    public const string MicOff = "";
    public const string Speaker = "";

    // header / footer
    public const string Edit = "";            // pencil
    public const string Check = "";           // checkmark
    public const string Settings = "";        // gearshape.fill
    public const string Favorite = "";        // heart (outlined when Fill = false)
    public const string MoreVert = "";
    public const string Piano = "";           // Jam tab
    public const string PowerSettings = "";

    // rows
    public const string Tune = "";            // slider.vertical.3 (EQ toggle)
    public const string Close = "";           // xmark
    public const string Info = "";            // info.circle
    public const string AutoFix = "";         // wand.and.sparkles (AutoEQ)
    public const string DragHandle = "";      // line.3.horizontal
    public const string PushPin = "";         // pin / pin.fill (Fill)
    public const string Visibility = "";      // eye
    public const string VisibilityOff = "";   // eye.slash
    public const string ContentCopy = "";     // doc.on.doc
    public const string Warning = "";         // exclamationmark.triangle.fill
    public const string Error = "";
    public const string Add = "";
    public const string AddCircle = "";       // plus.circle
    public const string Delete = "";
    public const string Cancel = "";          // xmark.circle.fill
    public const string Search = "";          // magnifyingglass
    public const string Star = "";            // star / star.fill (Fill)
    public const string FileDownload = "";    // square.and.arrow.down
    public const string Lock = "";            // lock.fill
    public const string Bluetooth = "";
    public const string Globe = "";           // globe (public)
    public const string SpeakerGroup = "";    // hifispeaker.2.fill
    public const string ExpandMore = "";      // chevron.down
    public const string ArrowDropDown = "";
    public const string CheckBox = "";        // checkmark.square.fill
    public const string CheckBoxBlank = "";   // square
    public const string RadioChecked = "";    // checkmark.circle.fill
    public const string RadioUnchecked = "";  // circle
    public const string MusicNote = "";       // app icon fallback
    public const string KeyboardArrowUp = ""; // boost chevrons
    public const string RestartAlt = "";      // reset EQ

    /// <summary>Speaker glyph of a volume level (upstream buckets: &lt;0.01 / &lt;0.34 / &lt;0.67 / else) or muted.</summary>
    public static string SpeakerForVolume(double volume01, bool muted)
    {
        if (muted) return VolumeOff;
        double v = double.IsNaN(volume01) ? 0 : volume01;
        if (v < 0.01) return VolumeMute;
        if (v < 0.67) return VolumeDown;
        return VolumeUp;
    }

    /// <summary>Microphone glyph (slashed when muted).</summary>
    public static string MicrophoneFor(bool muted) => muted ? MicOff : Mic;

    /// <summary>
    /// Device glyph: icon override (a <see cref="DeviceIconCatalog"/> key) ▸ form factor / transport ▸ speaker
    /// (input fallback: mic).
    /// </summary>
    public static string ForDevice(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (DeviceIconCatalog.Find(device.IconOverride) is { } entry) return entry.Glyph;
        return AutomaticForDevice(device);
    }

    /// <summary>Automatic device glyph, ignoring any icon override.</summary>
    public static string AutomaticForDevice(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.IsInput)
        {
            return device.FormFactor == DeviceFormFactor.Headset ? "" : Mic;
        }
        return device.FormFactor switch
        {
            DeviceFormFactor.Headphones => "",
            DeviceFormFactor.Headset or DeviceFormFactor.Handset => "",
            DeviceFormFactor.DigitalDisplay => "",
            _ => device.Transport switch
            {
                DeviceTransport.Hdmi or DeviceTransport.DisplayPort => "",
                DeviceTransport.Bluetooth => "",
                DeviceTransport.Usb => "",
                _ => Speaker,
            },
        };
    }
}

/// <summary>One icon of the device icon picker (key persisted in <c>deviceIconOverrides</c>).</summary>
/// <param name="Key">Persisted key (lower-case, Material Symbols name or one of the 12 legacy keys).</param>
/// <param name="Label">Narrator name / tooltip.</param>
/// <param name="Glyph">Material Symbols Rounded code point.</param>
/// <param name="Category">Picker section (<see cref="DeviceIconCatalog.Categories"/>).</param>
/// <param name="Keywords">Search keywords (lower-case).</param>
/// <param name="SegoeGlyph">Closest Segoe Fluent Icons glyph (tray icon renderer).</param>
public sealed record DeviceIconCatalogEntry(string Key, string Label, string Glyph, string Category, IReadOnlyList<string> Keywords, string SegoeGlyph)
{
    /// <summary>True when every whitespace-separated term of <paramref name="query"/> matches the key, label or a keyword.</summary>
    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (string term in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool hit = Key.Contains(term, StringComparison.OrdinalIgnoreCase)
                || Label.Contains(term, StringComparison.OrdinalIgnoreCase)
                || Keywords.Any(k => k.Contains(term, StringComparison.OrdinalIgnoreCase));
            if (!hit) return false;
        }
        return true;
    }
}

/// <summary>
/// Device icon catalog (upstream <c>Models/DeviceIconCatalog.swift</c>, mapped to Material Symbols Rounded): five
/// categories plus name / transport based suggestions and keyword search. The 12 keys used by earlier builds
/// (<c>speakers</c>, <c>headphones</c>, <c>headset</c>, <c>monitor</c>, <c>laptop</c>, <c>microphone</c>, <c>bluetooth</c>,
/// <c>usb</c>, <c>phone</c>, <c>game</c>, <c>car</c>, <c>music</c>) are catalog keys, so stored overrides keep resolving.
/// </summary>
public static class DeviceIconCatalog
{
    public const string HeadphonesCategory = "Headphones & Earbuds";
    public const string SpeakersCategory = "Speakers";
    public const string ComputersCategory = "Computers & Displays";
    public const string MicrophonesCategory = "Microphones";
    public const string OtherCategory = "Connectors & Other";

    /// <summary>Section titles in display order.</summary>
    public static IReadOnlyList<string> Categories { get; } = new[]
    {
        HeadphonesCategory, SpeakersCategory, ComputersCategory, MicrophonesCategory, OtherCategory,
    };

    private const string SegoeSpeakers = "";
    private const string SegoeHeadphone = "";
    private const string SegoeHeadset = "";
    private const string SegoeMonitor = "";
    private const string SegoeLaptop = "";
    private const string SegoeMic = "";
    private const string SegoeBluetooth = "";
    private const string SegoeUsb = "";
    private const string SegoePhone = "";
    private const string SegoeGame = "";
    private const string SegoeCar = "";
    private const string SegoeMusic = "";

    /// <summary>Every icon, grouped by <see cref="Categories"/> order.</summary>
    public static IReadOnlyList<DeviceIconCatalogEntry> All { get; } = new DeviceIconCatalogEntry[]
    {
        // ---------------------------------------------------------------- Headphones & Earbuds
        E("headphones", "Headphones", "", HeadphonesCategory, SegoeHeadphone, "over-ear", "on-ear", "cans", "studio"),
        E("headset", "Headset", "", HeadphonesCategory, SegoeHeadset, "gaming", "call", "office"),
        E("headset_mic", "Headset with microphone", "", HeadphonesCategory, SegoeHeadset, "gaming", "call", "boom", "mic"),
        E("earbuds", "Earbuds", "", HeadphonesCategory, SegoeHeadphone, "in-ear", "buds", "airpods", "galaxy", "pixel", "true wireless"),
        E("earbuds_battery", "Earbuds case", "", HeadphonesCategory, SegoeHeadphone, "case", "charging", "airpods", "buds"),
        E("headphones_battery", "Wireless headphones", "", HeadphonesCategory, SegoeHeadphone, "bluetooth", "wireless", "battery"),
        E("bluetooth_audio", "Bluetooth headphones", "", HeadphonesCategory, SegoeBluetooth, "bluetooth", "wireless", "a2dp"),
        E("spatial_audio", "Spatial audio", "", HeadphonesCategory, SegoeHeadphone, "3d", "surround", "atmos", "head tracking"),
        E("noise_control_off", "Noise cancelling", "", HeadphonesCategory, SegoeHeadphone, "anc", "noise", "transparency"),
        E("hearing", "Hearing aid", "", HeadphonesCategory, SegoeHeadphone, "hearing", "ear", "accessibility"),

        // ---------------------------------------------------------------- Speakers
        E("speakers", "Speakers", "", SpeakersCategory, SegoeSpeakers, "speaker", "hifi", "bookshelf", "monitor speaker"),
        E("speaker_group", "Stereo pair", "", SpeakersCategory, SegoeSpeakers, "stereo", "pair", "two", "hifi"),
        E("surround_sound", "Surround sound", "", SpeakersCategory, SegoeSpeakers, "5.1", "7.1", "home theater", "receiver", "avr"),
        E("theaters", "Home theater", "", SpeakersCategory, SegoeSpeakers, "cinema", "receiver", "avr", "projector"),
        E("live_tv", "Soundbar / TV", "", SpeakersCategory, SegoeMonitor, "soundbar", "tv", "television"),
        E("speaker_phone", "Speakerphone", "", SpeakersCategory, SegoePhone, "conference", "phone", "meeting"),
        E("campaign", "Loudspeaker", "", SpeakersCategory, SegoeSpeakers, "pa", "megaphone", "loud", "party"),
        E("radio", "Radio", "", SpeakersCategory, SegoeMusic, "radio", "receiver", "tuner", "retro"),
        E("album", "Record player", "", SpeakersCategory, SegoeMusic, "vinyl", "turntable", "record"),
        E("music", "Music", "", SpeakersCategory, SegoeMusic, "note", "player", "music"),
        E("library_music", "Music library", "", SpeakersCategory, SegoeMusic, "library", "collection"),
        E("piano", "Piano / keyboard", "", SpeakersCategory, SegoeMusic, "instrument", "keyboard", "synth", "midi"),
        E("graphic_eq", "Audio interface", "", SpeakersCategory, SegoeSpeakers, "interface", "dac", "mixer", "waveform"),
        E("volume_up", "Speaker volume", "", SpeakersCategory, SegoeSpeakers, "speaker", "sound", "loud"),

        // ---------------------------------------------------------------- Computers & Displays
        E("laptop", "Laptop", "", ComputersCategory, SegoeLaptop, "notebook", "built-in", "internal", "realtek"),
        E("laptop_windows", "Windows laptop", "", ComputersCategory, SegoeLaptop, "notebook", "surface", "windows"),
        E("laptop_mac", "MacBook", "", ComputersCategory, SegoeLaptop, "mac", "apple", "notebook"),
        E("laptop_chromebook", "Chromebook", "", ComputersCategory, SegoeLaptop, "chrome", "notebook"),
        E("computer", "Computer", "", ComputersCategory, SegoeMonitor, "pc", "desktop", "tower"),
        E("desktop_windows", "Desktop", "", ComputersCategory, SegoeMonitor, "pc", "desktop", "all-in-one"),
        E("desktop_mac", "iMac", "", ComputersCategory, SegoeMonitor, "mac", "apple", "all-in-one"),
        E("monitor", "Display", "", ComputersCategory, SegoeMonitor, "monitor", "screen", "hdmi", "displayport"),
        E("tv", "TV", "", ComputersCategory, SegoeMonitor, "television", "screen", "hdmi"),
        E("connected_tv", "Smart TV", "", ComputersCategory, SegoeMonitor, "television", "smart", "streaming"),
        E("cast", "Cast device", "", ComputersCategory, SegoeMonitor, "chromecast", "cast", "stream"),
        E("airplay", "AirPlay", "", ComputersCategory, SegoeMonitor, "airplay", "stream", "apple"),
        E("phone", "Phone", "", ComputersCategory, SegoePhone, "smartphone", "mobile", "android", "iphone"),
        E("phone_android", "Android phone", "", ComputersCategory, SegoePhone, "android", "mobile"),
        E("phone_iphone", "iPhone", "", ComputersCategory, SegoePhone, "iphone", "apple", "mobile"),
        E("tablet", "Tablet", "", ComputersCategory, SegoePhone, "tablet", "ipad"),
        E("tablet_mac", "iPad", "", ComputersCategory, SegoePhone, "ipad", "apple", "tablet"),
        E("videocam", "Camera / webcam", "", ComputersCategory, SegoeMic, "webcam", "camera", "video", "projector"),
        E("game", "Game controller", "", ComputersCategory, SegoeGame, "gaming", "controller", "xbox", "playstation", "console"),
        E("videogame_asset", "Game console", "", ComputersCategory, SegoeGame, "console", "gaming", "switch"),
        E("watch", "Watch", "", ComputersCategory, SegoePhone, "smartwatch", "wear"),
        E("car", "Car", "", ComputersCategory, SegoeCar, "car", "vehicle", "carplay", "android auto"),

        // ---------------------------------------------------------------- Microphones
        E("microphone", "Microphone", "", MicrophonesCategory, SegoeMic, "mic", "condenser", "studio"),
        E("mic_none", "Microphone (outline)", "", MicrophonesCategory, SegoeMic, "mic", "array"),
        E("keyboard_voice", "Dictation microphone", "", MicrophonesCategory, SegoeMic, "voice", "dictation", "mic"),
        E("mic_external_on", "External microphone", "", MicrophonesCategory, SegoeMic, "usb mic", "xlr", "external", "dynamic"),
        E("podcasts", "Podcast microphone", "", MicrophonesCategory, SegoeMic, "podcast", "broadcast", "streaming"),
        E("settings_voice", "Voice input", "", MicrophonesCategory, SegoeMic, "voice", "settings", "input"),
        E("record_voice_over", "Vocal microphone", "", MicrophonesCategory, SegoeMic, "vocal", "singing", "voice"),
        E("interpreter_mode", "Conference microphone", "", MicrophonesCategory, SegoeMic, "conference", "interpreter", "meeting"),
        E("voice_chat", "Voice chat", "", MicrophonesCategory, SegoeMic, "chat", "discord", "teams", "call"),

        // ---------------------------------------------------------------- Connectors & Other
        E("usb", "USB", "", OtherCategory, SegoeUsb, "usb", "dac", "dongle"),
        E("bluetooth", "Bluetooth", "", OtherCategory, SegoeBluetooth, "bluetooth", "wireless"),
        E("cable", "Cable", "", OtherCategory, SegoeSpeakers, "aux", "jack", "3.5mm", "line"),
        E("settings_input_hdmi", "HDMI", "", OtherCategory, SegoeMonitor, "hdmi", "arc", "earc"),
        E("settings_input_component", "Analog / optical", "", OtherCategory, SegoeSpeakers, "spdif", "optical", "toslink", "rca", "analog"),
        E("settings_input_antenna", "Wireless receiver", "", OtherCategory, SegoeBluetooth, "receiver", "dongle", "2.4ghz", "wireless"),
        E("lan", "Network audio", "", OtherCategory, SegoeSpeakers, "network", "dante", "aes67", "ethernet"),
        E("wifi", "Wi-Fi speaker", "", OtherCategory, SegoeSpeakers, "wifi", "wireless", "sonos", "network"),
        E("router", "Streamer", "", OtherCategory, SegoeSpeakers, "streamer", "network", "box"),
        E("memory", "Sound card", "", OtherCategory, SegoeSpeakers, "sound card", "chip", "internal", "pci"),
        E("developer_board", "Audio board", "", OtherCategory, SegoeSpeakers, "board", "dac", "internal"),
        E("dock", "Dock", "", OtherCategory, SegoeUsb, "dock", "hub", "station"),
        E("device_hub", "Hub", "", OtherCategory, SegoeUsb, "hub", "splitter"),
        E("devices_other", "Other device", "", OtherCategory, SegoeSpeakers, "other", "misc"),
        E("sensors", "Virtual device", "", OtherCategory, SegoeSpeakers, "virtual", "loopback", "cable", "voicemeeter"),
        E("power", "Power", "", OtherCategory, SegoeSpeakers, "power", "plug"),
        E("home", "Home", "", OtherCategory, SegoeSpeakers, "home", "living room"),
        E("link", "Linked device", "", OtherCategory, SegoeSpeakers, "link", "chain", "group"),
    };

    private static readonly Dictionary<string, DeviceIconCatalogEntry> ByKey = All.ToDictionary(e => e.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Catalog entry of a persisted key (case-insensitive), or null.</summary>
    public static DeviceIconCatalogEntry? Find(string? key)
        => string.IsNullOrWhiteSpace(key) ? null : ByKey.TryGetValue(key.Trim(), out var entry) ? entry : null;

    /// <summary>Entries of one section.</summary>
    public static IReadOnlyList<DeviceIconCatalogEntry> InCategory(string category)
        => All.Where(e => string.Equals(e.Category, category, StringComparison.Ordinal)).ToList();

    /// <summary>Keyword search across the catalog (empty query = everything), in catalog order.</summary>
    public static IReadOnlyList<DeviceIconCatalogEntry> Search(string? query)
    {
        string q = (query ?? string.Empty).Trim();
        return q.Length == 0 ? All : All.Where(e => e.Matches(q)).ToList();
    }

    /// <summary>
    /// "Suggested" section: the automatic symbol first (input default <c>microphone</c>), then icons suggested by the
    /// device name / transport / form factor; no duplicates, at most 12.
    /// </summary>
    public static IReadOnlyList<DeviceIconCatalogEntry> Suggestions(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var keys = new List<string>();
        void Add(string key)
        {
            if (ByKey.ContainsKey(key) && !keys.Contains(key, StringComparer.OrdinalIgnoreCase)) keys.Add(key);
        }

        Add(AutomaticKey(device));
        string name = device.Name ?? string.Empty;
        bool Has(params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

        if (device.IsInput)
        {
            Add("microphone");
            if (Has("headset", "headphone")) Add("headset_mic");
            if (Has("webcam", "camera", "cam ")) Add("videocam");
            if (Has("usb", "yeti", "shure", "rode", "hyperx", "blue", "at2020", "elgato")) Add("mic_external_on");
            if (Has("array", "realtek", "intel", "internal")) Add("mic_none");
            Add("podcasts");
            Add("record_voice_over");
        }
        else
        {
            if (Has("airpods", "buds", "earbud", "earphone", "in-ear")) { Add("earbuds"); Add("earbuds_battery"); }
            if (Has("headphone", "wh-", "qc", "quietcomfort", "momentum", "hd ", "sennheiser", "beyerdynamic", "akg")) Add("headphones");
            if (Has("headset", "hands-free", "hands free", "arctis", "kraken", "cloud")) { Add("headset"); Add("headset_mic"); }
            if (Has("tv", "television", "bravia", "lg ", "samsung")) { Add("tv"); Add("live_tv"); }
            if (Has("monitor", "display", "dell", "hdmi", "displayport", "nvidia", "amd high definition")) { Add("monitor"); Add("settings_input_hdmi"); }
            if (Has("soundbar", "sound bar")) Add("live_tv");
            if (Has("receiver", "avr", "denon", "yamaha", "onkyo", "marantz")) { Add("surround_sound"); Add("theaters"); }
            if (Has("speaker", "sonos", "jbl", "bose", "ue ", "boom")) { Add("speakers"); Add("speaker_group"); }
            if (Has("dac", "interface", "focusrite", "scarlett", "motu", "audient", "fiio", "schiit")) { Add("graphic_eq"); Add("usb"); }
            if (Has("virtual", "cable", "voicemeeter", "vb-audio", "loopback")) Add("sensors");
            if (Has("spdif", "s/pdif", "optical", "digital output")) Add("settings_input_component");
            switch (device.Transport)
            {
                case DeviceTransport.Bluetooth: Add("bluetooth_audio"); Add("bluetooth"); break;
                case DeviceTransport.Usb: Add("usb"); break;
                case DeviceTransport.Hdmi:
                case DeviceTransport.DisplayPort: Add("monitor"); Add("settings_input_hdmi"); break;
            }
            Add("speakers");
            Add("headphones");
            Add("laptop");
        }
        return keys.Take(12).Select(k => ByKey[k]).ToList();
    }

    /// <summary>Catalog key of the automatic symbol (what <see cref="M3Glyphs.AutomaticForDevice"/> shows).</summary>
    public static string AutomaticKey(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.IsInput) return device.FormFactor == DeviceFormFactor.Headset ? "headset_mic" : "microphone";
        return device.FormFactor switch
        {
            DeviceFormFactor.Headphones => "headphones",
            DeviceFormFactor.Headset or DeviceFormFactor.Handset => "headset",
            DeviceFormFactor.DigitalDisplay => "monitor",
            _ => device.Transport switch
            {
                DeviceTransport.Hdmi or DeviceTransport.DisplayPort => "monitor",
                DeviceTransport.Bluetooth => "headphones",
                DeviceTransport.Usb => "usb",
                _ => "speakers",
            },
        };
    }

    private static DeviceIconCatalogEntry E(string key, string label, string glyph, string category, string segoe, params string[] keywords)
        => new(key, label, glyph, category, keywords, segoe);
}
