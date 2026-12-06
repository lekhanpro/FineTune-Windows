// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// Where an <see cref="EQPanelViewModel"/> reads and writes its 10-band curve. The app rows use
/// <see cref="AppEQPanelBackend"/> (per-app EQ through the coordinator); the Jam Room uses
/// <c>JamRoomEQBackend</c> (settings.jamRoom.eq). User presets are always the shared coordinator list.
/// </summary>
public interface IEQPanelBackend
{
    /// <summary>Owner of the shared user preset list (<see cref="AudioEngineCoordinator.UserEQPresets"/>).</summary>
    AudioEngineCoordinator Coordinator { get; }

    /// <summary>The current curve + enabled flag.</summary>
    EQSettings Current { get; }

    /// <summary>False shows the Tier B callout (the target needs the Full DSP engine).</summary>
    bool IsFullDspAvailable { get; }

    /// <summary>The curve changed outside the panel (or after a write): the panel re-reads <see cref="Current"/>.</summary>
    event EventHandler? Changed;

    void SetEnabled(bool enabled);

    void SetBand(int band, float gainDb);

    /// <summary>Replaces the whole curve (presets, reset).</summary>
    void Apply(EQSettings settings);

    /// <summary>Tier B callout action.</summary>
    void RequestInstallFullDsp();

    /// <summary>Stops raising <see cref="Changed"/> (panel detached).</summary>
    void Detach();
}

/// <summary>Per-app EQ (spec §6 <c>EQPanelView</c> of an app row).</summary>
public sealed class AppEQPanelBackend : IEQPanelBackend
{
    private readonly AudioApp _app;
    private readonly TrayPopupViewModel _owner;
    private bool _attached = true;

    public AppEQPanelBackend(AudioApp app, AudioEngineCoordinator coordinator, TrayPopupViewModel owner)
    {
        _app = app ?? throw new ArgumentNullException(nameof(app));
        Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _app.PropertyChanged += OnAppPropertyChanged;
    }

    public AudioApp App => _app;

    public AudioEngineCoordinator Coordinator { get; }

    public EQSettings Current => _app.EQ ?? EQSettings.Flat;

    public bool IsFullDspAvailable => _owner.IsFullDspAvailable;

    public event EventHandler? Changed;

    public void SetEnabled(bool enabled) => Coordinator.SetAppEQEnabled(_app.AppId, enabled);

    public void SetBand(int band, float gainDb) => Coordinator.SetAppEQBand(_app.AppId, band, gainDb);

    public void Apply(EQSettings settings) => Coordinator.SetAppEQ(_app.AppId, settings);

    public void RequestInstallFullDsp() => _owner.RequestInstallFullDsp();

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _app.PropertyChanged -= OnAppPropertyChanged;
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AudioApp.EQ)) Changed?.Invoke(this, EventArgs.Empty);
    }
}
