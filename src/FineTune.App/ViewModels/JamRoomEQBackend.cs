// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// <see cref="IEQPanelBackend"/> over settings.jamRoom.eq: the Jam Room's input EQ reuses the app EQ panel
/// (presets, user presets, 10 bands). The Jam chain runs its EQ in both engine tiers, so no Tier B callout.
/// </summary>
public sealed class JamRoomEQBackend : IEQPanelBackend
{
    private readonly JamRoomService _jam;
    private bool _attached = true;

    public JamRoomEQBackend(JamRoomService jam, AudioEngineCoordinator coordinator)
    {
        _jam = jam ?? throw new ArgumentNullException(nameof(jam));
        Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _jam.PropertyChanged += OnJamPropertyChanged;
    }

    public AudioEngineCoordinator Coordinator { get; }

    public EQSettings Current => _jam.Settings.EQ ?? EQSettings.Flat;

    public bool IsFullDspAvailable => true;

    public event EventHandler? Changed;

    public void SetEnabled(bool enabled) => _jam.UpdateSettings(s => s.EQ = (s.EQ ?? EQSettings.Flat).WithEnabled(enabled));

    public void SetBand(int band, float gainDb) => _jam.UpdateSettings(s => s.EQ = (s.EQ ?? EQSettings.Flat).WithBand(band, gainDb));

    public void Apply(EQSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var copy = settings.Normalized();
        _jam.UpdateSettings(s => s.EQ = copy);
    }

    public void RequestInstallFullDsp()
    {
        // The Jam Room EQ never needs the virtual sink.
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _jam.PropertyChanged -= OnJamPropertyChanged;
    }

    private void OnJamPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(JamRoomService.Settings)) Changed?.Invoke(this, EventArgs.Empty);
    }
}
