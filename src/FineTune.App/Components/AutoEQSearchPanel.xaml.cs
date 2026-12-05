// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.InteropServices;
using FineTune.DesignSystem;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Content of the AutoEQ popover of an output device (spec §6 <c>AutoEQPicker</c> / <c>AutoEQSearchPanel</c>): search
/// input, "No correction", "Correction" toggle, "Preamp" toggle, "Favorites" star list, search results with the
/// <c>measuredBy</c> subtitle and "Import ParametricEQ.txt..." (FileOpenPicker initialised with the popup HWND through
/// <c>WinRT.Interop.InitializeWithWindow</c>; the popup's light dismiss is suspended around the OS dialog and the
/// popover re-opens afterwards). Shows the Tier B callout while the engine is driverless.
/// </summary>
public sealed partial class AutoEQSearchPanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AutoEQPickerViewModel), typeof(AutoEQSearchPanel), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty HostFlyoutProperty = DependencyProperty.Register(
        nameof(HostFlyout), typeof(FlyoutBase), typeof(AutoEQSearchPanel), new PropertyMetadata(null));

    public static readonly DependencyProperty FlyoutAnchorProperty = DependencyProperty.Register(
        nameof(FlyoutAnchor), typeof(FrameworkElement), typeof(AutoEQSearchPanel), new PropertyMetadata(null));

    private bool _importing;
    private bool _reopenPending;

    public AutoEQSearchPanel()
    {
        InitializeComponent();
        SearchBox.KeyDown += OnSearchBoxKeyDown;
        // Flyout content is (re)loaded every time the popover opens: focus the search box then.
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(FocusSearchBox);
        UpdateEnabled();
    }

    /// <summary>Raised after the import file dialog returned (picked, cancelled or failed) and the import finished.</summary>
    public event EventHandler? ImportDialogClosed;

    /// <summary>The device's AutoEQ picker view model (<c>DeviceRowViewModel.AutoEQPicker</c>).</summary>
    public AutoEQPickerViewModel? ViewModel
    {
        get => (AutoEQPickerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Optional: the flyout hosting this panel (re-opened after the OS file dialog; search box focused on open).</summary>
    public FlyoutBase? HostFlyout
    {
        get => (FlyoutBase?)GetValue(HostFlyoutProperty);
        set => SetValue(HostFlyoutProperty, value);
    }

    /// <summary>Optional: the element <see cref="HostFlyout"/> is re-opened at (the row's wand button).</summary>
    public FrameworkElement? FlyoutAnchor
    {
        get => (FrameworkElement?)GetValue(FlyoutAnchorProperty);
        set => SetValue(FlyoutAnchorProperty, value);
    }

    /// <summary>
    /// Optional explicit owner window for the file picker. When zero the panel resolves the HWND of the window hosting
    /// it (<c>XamlRoot.ContentIslandEnvironment.AppWindowId</c>).
    /// </summary>
    public IntPtr OwnerWindowHandle { get; set; }

    // x:Bind helpers -----------------------------------------------------------------------------------------------

    public static string CheckGlyph => Glyphs.CheckMark;

    public static string OpenFileGlyph => Glyphs.OpenFile;

    public static Visibility VisibleIfAny(bool a, bool b) => a || b ? Visibility.Visible : Visibility.Collapsed;

    public static string StatusLine(string? status, bool busy) =>
        !string.IsNullOrEmpty(status) ? status : busy ? "Applying…" : string.Empty;

    public static string Upper(string? text) => (text ?? string.Empty).ToUpperInvariant();

    // public API ---------------------------------------------------------------------------------------------------

    /// <summary>Moves keyboard focus into the search box.</summary>
    public void FocusSearchBox()
    {
        if (SearchBox.XamlRoot is null) return;
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectAll();
    }

    /// <summary>Runs the "Import ParametricEQ.txt..." flow (FileOpenPicker → import → select + enable).</summary>
    public async Task ImportAsync()
    {
        var vm = ViewModel;
        if (vm is null || _importing) return;
        _importing = true;
        LocalErrorText.Visibility = Visibility.Collapsed;

        // Resolve the owner window while the panel is still in the popup's visual tree.
        IntPtr hwnd = ResolveOwnerWindow();
        string? path = null;
        string? pickerError = null;

        vm.BeginImportDialog();
        try
        {
            if (hwnd == IntPtr.Zero)
            {
                pickerError = "Couldn't open the file picker (no owner window).";
            }
            else
            {
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.List,
                    SuggestedStartLocation = PickerLocationId.Downloads,
                    CommitButtonText = "Import",
                };
                foreach (string type in vm.ImportFileTypes) picker.FileTypeFilter.Add(type);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                var file = await picker.PickSingleFileAsync();
                path = file?.Path;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            pickerError = "Couldn't open the file picker: " + ex.Message;
        }
        finally
        {
            // Restores light dismiss; the popup re-shows / re-anchors itself on ExternalDialogClosed.
            vm.EndImportDialog();
        }

        try
        {
            if (!string.IsNullOrEmpty(path) && ReferenceEquals(ViewModel, vm))
            {
                await vm.ImportFileAsync(path);
            }
        }
        finally
        {
            _importing = false;
        }

        if (pickerError is not null)
        {
            LocalErrorText.Text = pickerError;
            LocalErrorText.Visibility = Visibility.Visible;
        }

        ScheduleReopen();
        ImportDialogClosed?.Invoke(this, EventArgs.Empty);
    }

    // internals ----------------------------------------------------------------------------------------------------

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (AutoEQSearchPanel)d;
        panel.LocalErrorText.Visibility = Visibility.Collapsed;
        panel.UpdateEnabled();
    }

    private void UpdateEnabled()
    {
        bool hasVm = ViewModel is not null;
        SearchBox.IsEnabled = hasVm;
        ImportButton.IsEnabled = hasVm;
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await ImportAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _importing = false;
            LocalErrorText.Text = "Import failed: " + ex.Message;
            LocalErrorText.Visibility = Visibility.Visible;
        }
    }

    private void OnInstallClick(object sender, RoutedEventArgs e) => HostFlyout?.Hide();

    private void OnSearchBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !string.IsNullOrEmpty(SearchBox.Text))
        {
            // First Esc clears the query; a second Esc lets the flyout close.
            SearchBox.Text = string.Empty;
            e.Handled = true;
        }
    }

    private IntPtr ResolveOwnerWindow()
    {
        if (OwnerWindowHandle != IntPtr.Zero) return OwnerWindowHandle;
        var root = XamlRoot ?? FlyoutAnchor?.XamlRoot;
        try
        {
            var environment = root?.ContentIslandEnvironment;
            if (environment is not null)
            {
                IntPtr hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(environment.AppWindowId);
                if (hwnd != IntPtr.Zero) return hwnd;
            }
        }
        catch (COMException)
        {
            // Fall through: island environment not available for this root.
        }
        return IntPtr.Zero;
    }

    private void ScheduleReopen()
    {
        if (_reopenPending) return;
        var flyout = HostFlyout;
        var anchor = FlyoutAnchor;
        if (flyout is null || anchor is null) return;
        _reopenPending = true;
        // Give the popup window a moment to re-show and re-activate after the OS dialog before re-opening.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _reopenPending = false;
            if (flyout.IsOpen || anchor.XamlRoot is null || !anchor.IsLoaded) return;
            if (anchor.XamlRoot.IsHostVisible) flyout.ShowAt(anchor);
        });
    }
}
