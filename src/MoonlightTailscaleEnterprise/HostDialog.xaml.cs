using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscaleEnterprise;

/// <summary>
/// Personal mode: add / edit a PC. Company mode: pick a PC from the admin's catalog (details are read-only).
/// </summary>
public partial class HostDialog : Window
{
    private readonly List<(string Name, string Address)> _paired = new();
    private readonly List<HostConfig>? _catalog;
    private bool _wakeIdEdited;

    public HostConfig? Result { get; private set; }

    /// <summary>Personal mode.</summary>
    public HostDialog(HostConfig? existing)
    {
        InitializeComponent();
        _paired = Moonlight.PairedHosts();
        foreach (var p in _paired) NameBox.Items.Add(p.Name);
        WakeIdBox.TextChanged += (_, _) => { if (WakeIdBox.IsKeyboardFocused) _wakeIdEdited = true; };
        NameBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler((_, _) => SuggestWakeId()));

        if (existing != null)
        {
            Title = Heading.Text = "Edit PC";
            NameBox.Text = existing.Name;
            AddressBox.Text = existing.Address;
            var apps = existing.Apps.ToList();
            apps.Remove(existing.DefaultApp);
            apps.Insert(0, existing.DefaultApp);
            AppsBox.Text = string.Join(", ", apps);
            WakeIdBox.Text = existing.EffectiveWakeId;
            _wakeIdEdited = true;
        }
        else AppsBox.Text = "Desktop";
        Loaded += (_, _) => NameBox.Focus();
    }

    /// <summary>Company mode: choose from <paramref name="catalog"/>, skipping PCs already added.</summary>
    public HostDialog(IEnumerable<HostConfig> catalog, IEnumerable<string> alreadyAdded, string companyName)
    {
        InitializeComponent();
        var added = new HashSet<string>(alreadyAdded, StringComparer.OrdinalIgnoreCase);
        _catalog = catalog.Where(p => !added.Contains(p.Name)).ToList();

        Title = Heading.Text = "Add a company PC";
        ManagedNote.Text = $"These PCs are managed by {(string.IsNullOrWhiteSpace(companyName) ? "your admin" : companyName)}. " +
                           "Pick yours; ask your admin if it's missing.";
        ManagedNote.Visibility = Visibility.Visible;
        NameLabel.Text = "PC";
        NameHint.Visibility = Visibility.Collapsed;
        NameBox.IsEditable = false;
        foreach (var p in _catalog) NameBox.Items.Add(p.Name);
        foreach (var tb in new[] { AddressBox, AppsBox, WakeIdBox }) tb.IsReadOnly = true;
        if (_catalog.Count == 0)
        {
            ErrorText.Text = "You've already added every PC your admin has set up.";
            ErrorText.Visibility = Visibility.Visible;
            SaveButton.IsEnabled = false;
        }
        else NameBox.SelectedIndex = 0;
    }

    private void SuggestWakeId()
    {
        if (_catalog != null || _wakeIdEdited) return;
        WakeIdBox.Text = string.IsNullOrWhiteSpace(NameBox.Text) ? "" : Validation.SuggestWakeId(NameBox.Text);
    }

    private void NameBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NameBox.SelectedItem is not string name) return;

        if (_catalog != null)
        {
            var pc = _catalog.First(p => p.Name == name);
            AddressBox.Text = pc.Address;
            AppsBox.Text = string.Join(", ", pc.Apps);
            WakeIdBox.Text = pc.EffectiveWakeId;
            return;
        }

        var paired = _paired.FirstOrDefault(x => x.Name == name);
        if (string.IsNullOrWhiteSpace(AddressBox.Text) || _paired.Any(x => x.Address == AddressBox.Text))
            AddressBox.Text = paired.Address;
        var apps = Moonlight.AppsFor(name);
        if (apps.Count > 0)
        {
            var desktop = apps.FirstOrDefault(a => a == "Desktop");
            if (desktop != null) { apps.Remove(desktop); apps.Insert(0, desktop); }
            AppsBox.Text = string.Join(", ", apps);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_catalog != null)
        {
            if (NameBox.SelectedItem is not string name) return;
            Result = _catalog.First(p => p.Name == name);
            DialogResult = true;
            return;
        }

        var apps = AppsBox.Text.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToList();
        var cfg = new HostConfig
        {
            Name = NameBox.Text.Trim(),
            Address = AddressBox.Text.Trim(),
            Apps = apps,
            DefaultApp = apps.FirstOrDefault() ?? "",
            WakeId = WakeIdBox.Text.Trim(),
        };
        var errors = Validation.ValidateHost(cfg);
        if (errors.Count > 0)
        {
            ErrorText.Text = string.Join("\n", errors.Select(x => "• " + char.ToUpper(x[0]) + x[1..]));
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Result = cfg;
        DialogResult = true;
    }
}
