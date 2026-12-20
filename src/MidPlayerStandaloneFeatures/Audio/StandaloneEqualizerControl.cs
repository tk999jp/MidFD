using MidFD.StandaloneAudio.Dsp;
using MidFD.Localization;

namespace MidFD.StandaloneAudio;

internal sealed class StandaloneEqualizerControl : UserControl, MidFD.IStandalonePlayerPaletteTarget
{
    private sealed record PresetChoice(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly CheckBox _enabled = new() { Text = AppLocalization.Current.Get("player.audio.equalizerEnabled"), AutoSize = true };
    private readonly Label _statusLabel = new() { AutoSize = true };
    private readonly MidFD.MediaThemedComboBox _preset = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        DrawMode = DrawMode.OwnerDrawFixed,
        FlatStyle = FlatStyle.Flat,
        Width = 140
    };
    private readonly Button _flat = new()
    {
        Text = AppLocalization.Current.Get(GetPresetLabelKey("フラット")),
        AutoSize = true,
        AccessibleName = AppLocalization.Current.Get("player.audio.equalizerResetFlat")
    };
    private readonly Label _rangeLabel = new()
    {
        Text = AppLocalization.Current.Get("player.audio.equalizerRange"),
        AutoSize = true
    };
    private readonly TrackBar[] _gains = new TrackBar[EqualizerPresetCatalog.FrequenciesHz.Length];
    private readonly Label[] _values = new Label[EqualizerPresetCatalog.FrequenciesHz.Length];
    private readonly int[] _frequencies = EqualizerPresetCatalog.FrequenciesHz;
    private bool _updating;
    private bool _equalizerEnabled;
    private Color _primaryText = Color.Gainsboro;
    private Color _secondaryText = Color.Silver;
    private Color _accentColor = Color.DodgerBlue;

    internal event Action<ParametricEqualizerSettings>? EqualizerChanged;
    internal event Action? SettingsCommitted;

    internal StandaloneEqualizerControl(DspPipelineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Dock = DockStyle.Fill;
        MinimumSize = new Size(300, 240);
        Margin = Padding.Empty;
        Padding = new Padding(6, 4, 6, 4);
        BackColor = Color.FromArgb(31, 38, 47);
        ForeColor = Color.Gainsboro;
        AccessibleName = AppLocalization.Current.Get("player.audio.equalizerAccessibleName");

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = BackColor
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 198));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 0, 4),
            BackColor = BackColor
        };
        _enabled.Checked = settings.Equalizer.Enabled;
        _enabled.Margin = new Padding(2, 4, 8, 2);
        _enabled.CheckedChanged += (_, _) =>
        {
            if (_updating) return;
            _equalizerEnabled = _enabled.Checked;
            UpdateStatusLabel();
            PublishAndCommit();
        };
        _statusLabel.Margin = new Padding(0, 6, 8, 2);
        _preset.Items.AddRange(EqualizerPresetCatalog.GetPresetNames()
            .Select(name => new PresetChoice(name, AppLocalization.Current.Get(GetPresetLabelKey(name))))
            .ToArray());
        _preset.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index >= 0 && e.Index < _preset.Items.Count && _preset.Items[e.Index] is PresetChoice choice)
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    choice.Label,
                    _preset.Font,
                    e.Bounds,
                    e.ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
            e.DrawFocusRectangle();
        };
        _preset.AccessibleName = AppLocalization.Current.Get("player.audio.equalizerPresetAccessibleName");
        _preset.Margin = new Padding(2, 2, 6, 2);
        _preset.SelectedItem = _preset.Items.OfType<PresetChoice>().First(item => item.Key == "カスタム");
        _preset.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating && _preset.SelectedItem is PresetChoice choice && choice.Key != "カスタム") ApplyPreset(choice.Key);
        };
        _flat.Margin = new Padding(0, 1, 6, 2);
        _flat.Click += (_, _) => ApplyPreset("フラット");
        _rangeLabel.Margin = new Padding(2, 6, 0, 2);

        var presetLabel = new Label
        {
            Text = AppLocalization.Current.Get("player.audio.preset"),
            AutoSize = true,
            Margin = new Padding(2, 6, 2, 2)
        };
        header.Controls.AddRange([_enabled, _statusLabel, presetLabel, _preset, _flat, _rangeLabel]);

        var bands = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = _gains.Length,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = new Padding(0, 2, 0, 0),
            BackColor = BackColor
        };
        for (int index = 0; index < _gains.Length; index++)
        {
            bands.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / _gains.Length));
            int bandIndex = index;
            int frequency = _frequencies[index];
            var frequencyLabel = new Label
            {
                Text = FormatFrequency(frequency),
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = ForeColor,
                BackColor = BackColor,
                Margin = Padding.Empty,
                AccessibleName = AppLocalization.Current.Format("player.audio.equalizerBandAccessibleName", FormatFrequency(frequency))
            };
            var slider = new TrackBar
            {
                Minimum = -12,
                Maximum = 12,
                TickFrequency = 3,
                TickStyle = TickStyle.Both,
                Orientation = Orientation.Vertical,
                AutoSize = false,
                Dock = DockStyle.Fill,
                MinimumSize = new Size(18, 120),
                MaximumSize = new Size(0, 154),
                SmallChange = 1,
                LargeChange = 3,
                Margin = Padding.Empty,
                AccessibleName = AppLocalization.Current.Format("player.audio.equalizerGainAccessibleName", FormatFrequency(frequency))
            };
            ParametricEqBand? stored = settings.Equalizer.Bands.ElementAtOrDefault(index);
            slider.Value = Math.Clamp((int)Math.Round(stored?.GainDb ?? 0f), slider.Minimum, slider.Maximum);
            var value = new Label
            {
                Text = FormatGain(slider.Value),
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = ForeColor,
                BackColor = BackColor,
                Margin = Padding.Empty,
                AccessibleName = $"{FormatFrequency(frequency)}: {slider.Value:+0;-0;0} dB"
            };
            _gains[index] = slider;
            _values[index] = value;
            slider.ValueChanged += (_, _) =>
            {
                value.Text = FormatGain(slider.Value);
                value.AccessibleName = $"{FormatFrequency(_frequencies[bandIndex])}: {slider.Value:+0;-0;0} dB";
                if (!_updating) { UpdatePresetSelection(); Publish(); }
            };
            slider.MouseUp += (_, _) => SettingsCommitted?.Invoke();
            slider.KeyUp += (_, _) => SettingsCommitted?.Invoke();
            bands.Controls.Add(frequencyLabel, index, 0);
            bands.Controls.Add(slider, index, 1);
            bands.Controls.Add(value, index, 2);
        }
        bands.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        bands.RowStyles.Add(new RowStyle(SizeType.Absolute, 152));
        bands.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(bands, 0, 1);
        root.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = BackColor }, 0, 2);
        Controls.Add(root);
        LoadSettings(settings.Equalizer);
    }

    public void ApplyPalette(Color background, Color primaryText, Color secondaryText, Color accent, bool highContrast)
    {
        _primaryText = primaryText;
        _secondaryText = secondaryText;
        _accentColor = accent;
        BackColor = background;
        ForeColor = primaryText;
        ApplyPaletteToChildren(this, background, primaryText, secondaryText, accent, highContrast);
        UpdateStatusLabel();
    }

    private static void ApplyPaletteToChildren(Control parent, Color background, Color primaryText, Color secondaryText, Color accent, bool highContrast)
    {
        foreach (Control child in parent.Controls)
        {
            child.BackColor = background;
            if (child is MidFD.MediaThemedComboBox themed)
            {
                themed.ApplyPalette(ControlPaint.Dark(background, 0.08f), primaryText, secondaryText, accent, highContrast);
            }
            else if (child is Label label)
            {
                label.ForeColor = label.Text.Contains("dB", StringComparison.Ordinal) ? secondaryText : primaryText;
            }
            else if (child is CheckBox or ComboBox or TrackBar)
            {
                child.ForeColor = primaryText;
            }
            else if (child is Button button)
            {
                button.ForeColor = primaryText;
                button.BackColor = highContrast ? SystemColors.Control : ControlPaint.Dark(background, 0.08f);
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = highContrast ? SystemColors.WindowText : accent;
            }
            ApplyPaletteToChildren(child, background, primaryText, secondaryText, accent, highContrast);
        }
    }

    private void LoadSettings(ParametricEqualizerSettings settings)
    {
        _updating = true;
        _equalizerEnabled = settings.Enabled;
        _enabled.Checked = settings.Enabled;
        SelectPreset(EqualizerPresetCatalog.DetectPreset(_gains.Select(slider => (float)slider.Value)));
        _updating = false;
        UpdateStatusLabel();
    }

    internal void SetCommittedSettings(ParametricEqualizerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _updating = true;
        try
        {
            _equalizerEnabled = settings.Enabled;
            _enabled.Checked = settings.Enabled;
            for (int index = 0; index < _gains.Length; index++)
            {
                int gain = Math.Clamp((int)Math.Round(settings.Bands.ElementAtOrDefault(index)?.GainDb ?? 0f), -12, 12);
                _gains[index].Value = gain;
                _values[index].Text = FormatGain(gain);
                _values[index].AccessibleName = $"{FormatFrequency(_frequencies[index])}: {gain:+0;-0;0} dB";
            }
            SelectPreset(EqualizerPresetCatalog.DetectPreset(_gains.Select(slider => (float)slider.Value)));
        }
        finally { _updating = false; }
        UpdateStatusLabel();
    }

    private void UpdateStatusLabel()
    {
        _statusLabel.Text = AppLocalization.Current.Get(
            _equalizerEnabled ? "player.audio.equalizerStatusActive" : "player.audio.equalizerStatusBypassed");
        _statusLabel.ForeColor = _equalizerEnabled ? _accentColor : _secondaryText;
    }

    private void ApplyPreset(string name)
    {
        int[] values = EqualizerPresetCatalog.GetGains(name);
        _updating = true;
        try
        {
            for (int index = 0; index < _gains.Length; index++)
            {
                _gains[index].Value = values[index];
                _values[index].Text = FormatGain(values[index]);
                _values[index].AccessibleName = $"{FormatFrequency(_frequencies[index])}: {values[index]:+0;-0;0} dB";
            }
            SelectPreset(EqualizerPresetCatalog.DetectPreset(values.Select(value => (float)value)));
        }
        finally { _updating = false; }
        PublishAndCommit();
    }

    private void UpdatePresetSelection()
    {
        string detected = EqualizerPresetCatalog.DetectPreset(_gains.Select(slider => (float)slider.Value));
        _updating = true;
        try { SelectPreset(detected); }
        finally { _updating = false; }
    }

    private void PublishAndCommit()
    {
        Publish();
        SettingsCommitted?.Invoke();
    }

    private void Publish()
        => EqualizerChanged?.Invoke(EqualizerPresetCatalog.CreateSettings(_equalizerEnabled, _gains.Select(slider => (float)slider.Value).ToArray()));

    private void SelectPreset(string key)
    {
        PresetChoice? choice = _preset.Items.OfType<PresetChoice>().FirstOrDefault(item => item.Key == key);
        _preset.SelectedItem = choice;
    }

    private static string GetPresetLabelKey(string preset) => preset switch
    {
        "フラット" => "player.audio.equalizerPreset.flat",
        "低音強調" => "player.audio.equalizerPreset.bassBoost",
        "ボーカル強調" => "player.audio.equalizerPreset.vocalBoost",
        "高音強調" => "player.audio.equalizerPreset.trebleBoost",
        "ロック" => "player.audio.equalizerPreset.rock",
        "ポップ" => "player.audio.equalizerPreset.pop",
        "ダンス" => "player.audio.equalizerPreset.dance",
        "クラシック" => "player.audio.equalizerPreset.classical",
        "ジャズ" => "player.audio.equalizerPreset.jazz",
        "低音＋高音" => "player.audio.equalizerPreset.bassTreble",
        "会話" => "player.audio.equalizerPreset.speech",
        "低音抑制" => "player.audio.equalizerPreset.bassReduction",
        _ => "player.audio.equalizerPreset.custom"
    };

    private static string FormatFrequency(int frequency) => frequency >= 1000 ? $"{frequency / 1000f:0.#}k" : frequency.ToString();
    private static string FormatGain(int gain) => $"{gain:+0;-0;0}";
}
