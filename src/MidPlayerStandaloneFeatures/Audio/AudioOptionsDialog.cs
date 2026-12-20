using MidFD.StandaloneAudio.Dsp;
using MidFD.Localization;

namespace MidFD.StandaloneAudio;

internal sealed record AudioDspPreviewActions(
    Action<DspPipelineSettings> Update,
    Action Restore,
    Action End);

internal sealed class AudioOptionsDialog : Form
{
    internal enum InitialPage
    {
        Output,
        Effects
    }

    private readonly ComboBox _devices = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly RadioButton _shared = new() { Text = AppLocalization.Current.Get("player.audio.shared"), AutoSize = true };
    private readonly RadioButton _exclusive = new() { Text = AppLocalization.Current.Get("player.audio.exclusive"), AutoSize = true };
    private readonly NumericUpDown _latency = Number(20, 500, 100, 10, 90);
    private readonly CheckBox _compressorEnabled = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly NumericUpDown _threshold = Number(-60, 0, -18, 1, 78);
    private readonly NumericUpDown _ratio = Number(1, 20, 3, 0.5m, 78);
    private readonly CheckBox _limiterEnabled = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly NumericUpDown _ceiling = Number(10, 100, 98, 1, 78);
    private readonly CheckBox _crossfeedEnabled = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly NumericUpDown _crossfeedAmount = Number(0, 50, 15, 1, 78);
    private readonly CheckBox _reverbEnabled = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly NumericUpDown _reverbWet = Number(0, 75, 18, 1, 78);
    private readonly CheckBox _stereoExpanderEnabled = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly NumericUpDown _stereoExpanderAmount = Number(100, 150, 125, 1, 78);
    private readonly DspPipelineSettings _initialDsp;
    private readonly AudioOutputCoordinator _output;
    private readonly AudioDspPreviewActions _previewActions;
    private readonly string? _initialDeviceId;
    private readonly bool _initialExclusiveMode;
    private readonly int _initialLatencyMilliseconds;
    private readonly Button _previewButton = new() { Text = AppLocalization.Current.Get("player.audio.preview"), Width = 90 };
    private bool _previewActive;

    public string? DeviceId => (_devices.SelectedItem as DeviceChoice)?.Device?.Id;
    public bool UseExclusiveMode => _exclusive.Checked;
    public int LatencyMilliseconds => decimal.ToInt32(_latency.Value);
    public DspPipelineSettings DspSettings => BuildDspSettings();

    public AudioOptionsDialog(AudioOutputCoordinator output)
        : this(output, output.ConfiguredDeviceId, output.ExclusiveMode, output.LatencyMilliseconds, output.Dsp.Settings, InitialPage.Output)
    {
    }

    internal AudioOptionsDialog(AudioOutputCoordinator output, string? deviceId, bool exclusiveMode,
        int latencyMilliseconds, DspPipelineSettings dspSettings)
        : this(output, deviceId, exclusiveMode, latencyMilliseconds, dspSettings, InitialPage.Output)
    {
    }

    internal AudioOptionsDialog(AudioOutputCoordinator output, string? deviceId, bool exclusiveMode,
        int latencyMilliseconds, DspPipelineSettings dspSettings, InitialPage initialPage)
        : this(output, deviceId, exclusiveMode, latencyMilliseconds, dspSettings, initialPage,
            previewAvailable: true, previewActions: null)
    {
    }

    internal AudioOptionsDialog(AudioOutputCoordinator output, string? deviceId, bool exclusiveMode,
        int latencyMilliseconds, DspPipelineSettings dspSettings, InitialPage initialPage,
        bool previewAvailable, AudioDspPreviewActions? previewActions, bool outputOnly = false)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _initialDsp = dspSettings ?? throw new ArgumentNullException(nameof(dspSettings));
        _previewActions = previewActions ?? new AudioDspPreviewActions(
            _output.Dsp.SetPreviewSettings, _output.Dsp.ClearPreviewSettings, _output.Dsp.ClearPreviewSettings);
        _initialDeviceId = deviceId;
        _initialExclusiveMode = exclusiveMode;
        _initialLatencyMilliseconds = latencyMilliseconds;
        Text = AppLocalization.Current.Get("player.audio.outputAndEffects");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        MinimumSize = new Size(760, 580);
        ClientSize = new Size(820, 620);

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 4) };
        var outputPage = new TabPage(AppLocalization.Current.Get("player.audio.output"));
        var effectsPage = new TabPage(AppLocalization.Current.Get("player.audio.effects"));
        outputPage.Controls.Add(BuildOutputPage());
        effectsPage.Controls.Add(BuildEffectsPage());
        tabs.TabPages.Add(outputPage);
        if (!outputOnly) tabs.TabPages.Add(effectsPage);
        tabs.SelectedIndex = !outputOnly && initialPage == InitialPage.Effects ? 1 : 0;
        if (outputOnly) Text = AppLocalization.Current.Get("player.audio.outputSettings");

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(6),
            WrapContents = false
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = AppLocalization.Current.Get("common.cancel"), DialogResult = DialogResult.Cancel, Width = 90 };
        _previewButton.Enabled = previewAvailable;
        _previewButton.Visible = tabs.SelectedIndex == 1;
        _previewButton.AccessibleName = AppLocalization.Current.Get("player.audio.previewToggleAccessibleName");
        _previewButton.Click += (_, _) => SetPreviewActive(!_previewActive);
        buttons.Controls.Add(_previewButton);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        Controls.Add(tabs);
        Controls.Add(buttons);
        tabs.SelectedIndexChanged += (_, _) =>
        {
            if (tabs.SelectedIndex != 1) SetPreviewActive(false);
            _previewButton.Visible = tabs.SelectedIndex == 1;
        };
        AcceptButton = ok;
        CancelButton = cancel;
        WirePreviewChanges();
        FormClosing += (_, _) =>
        {
            _previewActions.End();
            _previewActive = false;
        };
        if (!previewAvailable)
        {
            _previewButton.Text = AppLocalization.Current.Get("player.audio.previewUnavailable");
            _previewButton.AccessibleDescription = AppLocalization.Current.Get("player.audio.previewUnavailableDescription");
        }
    }

    private Control BuildOutputPage()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(22, 18, 22, 10),
            ColumnCount = 2,
            RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 3; row++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        AddOutputRow(layout, 0, AppLocalization.Current.Get("player.audio.outputDevice"), _devices);
        AddOutputRow(layout, 1, AppLocalization.Current.Get("player.audio.outputMode"), BuildOutputModeControl());
        AddOutputRow(layout, 2, AppLocalization.Current.Get("player.audio.latencyMilliseconds"), _latency);
        layout.Controls.Add(new Label
        {
            Text = AppLocalization.Current.Get("player.audio.outputSettingsApplyDescription"),
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 4, 0, 0)
        }, 1, 3);
        _shared.Checked = !_initialExclusiveMode;
        _exclusive.Checked = _initialExclusiveMode;
        _latency.Value = Math.Clamp(_initialLatencyMilliseconds, (int)_latency.Minimum, (int)_latency.Maximum);
        PopulateDevices();
        return layout;
    }

    private Control BuildOutputModeControl()
    {
        var modes = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty
        };
        modes.Controls.Add(_shared);
        modes.Controls.Add(_exclusive);
        return modes;
    }

    private Control BuildEffectsPage()
    {
        var effects = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            Margin = Padding.Empty,
            ColumnCount = 2,
            RowCount = 3,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        effects.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        effects.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        effects.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        effects.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        effects.RowStyles.Add(new RowStyle(SizeType.Percent, 33.34f));
        effects.Controls.Add(CreateEffectGroup(AppLocalization.Current.Get("player.audio.compressor"), AppLocalization.Current.Get("player.audio.compressorDescription"), _compressorEnabled,
            (AppLocalization.Current.Get("player.audio.thresholdDb"), _threshold), (AppLocalization.Current.Get("player.audio.ratio"), _ratio)), 0, 0);
        effects.Controls.Add(CreateEffectGroup(AppLocalization.Current.Get("player.audio.limiter"), AppLocalization.Current.Get("player.audio.limiterDescription"), _limiterEnabled,
            (AppLocalization.Current.Get("player.audio.ceilingPercent"), _ceiling), null), 1, 0);
        effects.Controls.Add(CreateEffectGroup(AppLocalization.Current.Get("player.audio.crossfeed"), AppLocalization.Current.Get("player.audio.crossfeedDescription"), _crossfeedEnabled,
            (AppLocalization.Current.Get("player.audio.amountPercent"), _crossfeedAmount), null), 0, 1);
        effects.Controls.Add(CreateEffectGroup(AppLocalization.Current.Get("player.audio.reverb"), AppLocalization.Current.Get("player.audio.reverbDescription"), _reverbEnabled,
            (AppLocalization.Current.Get("player.audio.reverbAmountPercent"), _reverbWet), null), 1, 1);
        effects.Controls.Add(CreateEffectGroup(AppLocalization.Current.Get("player.audio.stereoExpander"), AppLocalization.Current.Get("player.audio.stereoExpanderDescription"), _stereoExpanderEnabled,
            (AppLocalization.Current.Get("player.audio.widthPercent"), _stereoExpanderAmount), null), 0, 2);
        effects.Controls.Add(new Label
        {
            Text = AppLocalization.Current.Get("player.audio.effectsScopeDescription"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(8)
        }, 1, 2);
        LoadEffectSettings(_initialDsp);
        return effects;
    }

    private static Control CreateEffectGroup(
        string title,
        string description,
        CheckBox enabled,
        (string Label, NumericUpDown Value) first,
        (string Label, NumericUpDown Value)? second)
    {
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            Margin = new Padding(5),
            Padding = new Padding(10, 8, 10, 6)
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var descriptionLabel = new Label
        {
            Text = description,
            Dock = DockStyle.Fill,
            AutoSize = true,
            MaximumSize = new Size(320, 0),
            Margin = new Padding(2, 2, 2, 5)
        };
        var values = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty
        };
        values.Controls.Add(enabled);
        AddEffectValue(values, first);
        if (second.HasValue) AddEffectValue(values, second.Value);
        layout.Controls.Add(descriptionLabel, 0, 0);
        layout.Controls.Add(values, 0, 1);
        group.Controls.Add(layout);
        return group;
    }

    private static void AddEffectValue(FlowLayoutPanel panel, (string Label, NumericUpDown Value) input)
    {
        var unit = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        unit.Controls.Add(new Label
        {
            Text = input.Label,
            AutoSize = true,
            Margin = new Padding(4, 6, 0, 0)
        });
        unit.Controls.Add(input.Value);
        panel.Controls.Add(unit);
    }

    private void PopulateDevices()
    {
        _devices.Items.Clear();
        _devices.Items.Add(new DeviceChoice(null, AppLocalization.Current.Get("player.audio.defaultDevice")));
        try
        {
            foreach (StandaloneAudioOutputDevice device in _output.EnumerateDevices())
                _devices.Items.Add(new DeviceChoice(device, device.Name));
        }
        catch (Exception ex)
        {
            _devices.Items.Add(new DeviceChoice(null, AppLocalization.Current.Format("player.audio.deviceEnumerationFailed", ex.Message)));
        }

        int selected = 0;
        for (int index = 0; index < _devices.Items.Count; index++)
            if (_devices.Items[index] is DeviceChoice choice && choice.Device?.Id == _initialDeviceId && choice.Device is not null)
                selected = index;
        _devices.SelectedIndex = selected;
    }

    private void LoadEffectSettings(DspPipelineSettings settings)
    {
        _compressorEnabled.Checked = settings.Compressor.Enabled;
        _threshold.Value = Math.Clamp((decimal)settings.Compressor.ThresholdDb, _threshold.Minimum, _threshold.Maximum);
        _ratio.Value = Math.Clamp((decimal)settings.Compressor.Ratio, _ratio.Minimum, _ratio.Maximum);
        _limiterEnabled.Checked = settings.Limiter.Enabled;
        _ceiling.Value = Math.Clamp((decimal)(settings.Limiter.Ceiling * 100), _ceiling.Minimum, _ceiling.Maximum);
        _crossfeedEnabled.Checked = settings.Crossfeed.Enabled;
        _crossfeedAmount.Value = Math.Clamp((decimal)(settings.Crossfeed.Amount * 100), _crossfeedAmount.Minimum, _crossfeedAmount.Maximum);
        _reverbEnabled.Checked = settings.Reverb.Enabled;
        _reverbWet.Value = Math.Clamp((decimal)(settings.Reverb.Wet * 100), _reverbWet.Minimum, _reverbWet.Maximum);
        _stereoExpanderEnabled.Checked = settings.StereoExpander.Enabled;
        _stereoExpanderAmount.Value = Math.Clamp((decimal)(settings.StereoExpander.Amount * 100), _stereoExpanderAmount.Minimum, _stereoExpanderAmount.Maximum);
    }

    private DspPipelineSettings BuildDspSettings()
        => MergeEffectSettings(_initialDsp, _compressorEnabled.Checked, (float)_threshold.Value, (float)_ratio.Value,
            _limiterEnabled.Checked, (float)(_ceiling.Value / 100m), _crossfeedEnabled.Checked,
            (float)(_crossfeedAmount.Value / 100m), _reverbEnabled.Checked, (float)(_reverbWet.Value / 100m)) with
        {
            StereoExpander = _initialDsp.StereoExpander with
            {
                Enabled = _stereoExpanderEnabled.Checked,
                Amount = (float)(_stereoExpanderAmount.Value / 100m)
            }
        };

    private void WirePreviewChanges()
    {
        foreach (CheckBox checkBox in new[] { _compressorEnabled, _limiterEnabled, _crossfeedEnabled, _reverbEnabled, _stereoExpanderEnabled })
            checkBox.CheckedChanged += (_, _) => RefreshPreviewIfActive();
        foreach (NumericUpDown value in new[] { _threshold, _ratio, _ceiling, _crossfeedAmount, _reverbWet, _stereoExpanderAmount })
            value.ValueChanged += (_, _) => RefreshPreviewIfActive();
    }

    private void SetPreviewActive(bool active)
    {
        _previewActive = active;
        _previewButton.Text = AppLocalization.Current.Get(active ? "player.audio.previewOriginal" : "player.audio.preview");
        _previewButton.AccessibleDescription = active
            ? AppLocalization.Current.Get("player.audio.previewOriginalDescription")
            : AppLocalization.Current.Get("player.audio.previewDescription");
        if (active) _previewActions.Update(BuildDspSettings());
        else _previewActions.Restore();
    }

    private void RefreshPreviewIfActive()
    {
        if (_previewActive) _previewActions.Update(BuildDspSettings());
    }

    internal static DspPipelineSettings MergeEffectSettings(
        DspPipelineSettings initial,
        bool compressorEnabled,
        float compressorThresholdDb,
        float compressorRatio,
        bool limiterEnabled,
        float limiterCeiling,
        bool crossfeedEnabled,
        float crossfeedAmount,
        bool reverbEnabled,
        float reverbWet,
        bool? stereoExpanderEnabled = null,
        float? stereoExpanderAmount = null)
    {
        ArgumentNullException.ThrowIfNull(initial);
        return initial with
        {
            Compressor = initial.Compressor with
            {
                Enabled = compressorEnabled,
                ThresholdDb = compressorThresholdDb,
                Ratio = compressorRatio
            },
            Limiter = initial.Limiter with { Enabled = limiterEnabled, Ceiling = limiterCeiling },
            Crossfeed = initial.Crossfeed with { Enabled = crossfeedEnabled, Amount = crossfeedAmount },
            Reverb = initial.Reverb with { Enabled = reverbEnabled, Wet = reverbWet },
            StereoExpander = initial.StereoExpander with
            {
                Enabled = stereoExpanderEnabled ?? initial.StereoExpander.Enabled,
                Amount = stereoExpanderAmount ?? initial.StereoExpander.Amount
            }
        };
    }

    internal static bool ShouldRestorePreview(bool accepted, bool commitPreviewOnAccept)
        => !accepted || !commitPreviewOnAccept;

    private static void AddOutputRow(TableLayoutPanel layout, int row, string title, Control value)
    {
        layout.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) }, 0, row);
        layout.Controls.Add(value, 1, row);
    }

    private static NumericUpDown Number(decimal minimum, decimal maximum, decimal value, decimal increment, int width)
        => new() { Minimum = minimum, Maximum = maximum, Value = value, Increment = increment, Width = width, TextAlign = HorizontalAlignment.Right };

    private sealed record DeviceChoice(StandaloneAudioOutputDevice? Device, string Name)
    {
        public override string ToString() => Name;
    }
}
