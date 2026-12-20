using MidFD.StandaloneAudio.Dsp;
using MidFD.Localization;

namespace MidFD.StandaloneAudio;

internal sealed class StandaloneAudioDspControl :
    UserControl,
    MidFD.IStandalonePlayerPaletteTarget,
    MidFD.IStandalonePreferredHeightControl,
    MidFD.IStandaloneAudioDspHeaderHost
{
    private sealed record RoomChoice(string Id, string CanonicalLabel, string LabelKey, float Wet = 0, float Room = 0, float Damping = 0, float Width = 1)
    {
        public string DisplayLabel => AppLocalization.Current.Get(LabelKey);
        public override string ToString() => CanonicalLabel;
    }

    private static readonly RoomChoice[] Profiles = [
        new("concert", "コンサートホール", "player.audio.roomPreset.concert", .32f, .92f, .28f, 1.18f),
        new("live", "ライブハウス", "player.audio.roomPreset.live", .23f, .48f, .55f, 1.10f),
        new("listening-2ch", "リスニングルーム（5.1風・2ch）", "player.audio.roomPreset.listeningRoom2ch", .14f, .30f, .50f, 1.25f),
        new("booth", "録音ブース", "player.audio.roomPreset.recordingBooth", .06f, .20f, .70f, 1f),
        new("small-hall", "小ホール", "player.audio.roomPreset.smallHall", .18f, .58f, .48f, 1.08f),
        new("theatre", "劇場", "player.audio.roomPreset.theatre", .26f, .76f, .58f, 1.15f),
        new("cathedral", "大聖堂", "player.audio.roomPreset.cathedral", .38f, .96f, .34f, 1.24f),
        new("off", "空間効果オフ", "player.audio.roomPreset.off"), new("custom", "カスタム", "player.audio.roomPreset.custom")];
    internal event Action? EqualizerRequested;
    internal event Action? CloseRequested;
    private readonly MidFD.MediaThemedComboBox _room = new() { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, Width = 236, DropDownWidth = 270 };
    private readonly TrackBar _amount = new() { Minimum = 0, Maximum = 200, TickFrequency = 25, SmallChange = 5, LargeChange = 10, Width = 150, Height = 28 };
    private readonly Label _amountValue = new() { AutoSize = true, Width = 38, TextAlign = ContentAlignment.MiddleRight };
    private readonly CheckBox _reverbEnabled = new() { Text = AppLocalization.Current.Get("player.audio.reverb"), AutoSize = true };
    private readonly NumericUpDown _wet = Number(0, 75, 1);
    private readonly CheckBox _widthEnabled = new() { Text = AppLocalization.Current.Get("player.audio.stereoWidth"), AutoSize = true };
    private readonly NumericUpDown _width = Number(100, 150, 1);
    private readonly CheckBox _reflectionsEnabled = new() { Text = AppLocalization.Current.Get("player.audio.stereoReflections"), AutoSize = true };
    private readonly NumericUpDown _reflectionGainDb = Number(-18, 0, 1);
    private readonly CheckBox _compressor = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly CheckBox _limiter = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly CheckBox _crossfeed = new() { Text = AppLocalization.Current.Get("player.audio.enabled"), AutoSize = true };
    private readonly NumericUpDown _ratio = Number(1, 20, 1);
    private readonly NumericUpDown _threshold = Number(-60, 0, 1);
    private readonly NumericUpDown _ceiling = Number(10, 100, 1);
    private readonly NumericUpDown _crossAmount = Number(0, 50, 1);
    private readonly Button _applyButton = new() { Text = AppLocalization.Current.Get("common.apply"), AutoSize = true };
    private readonly Button _cancelButton = new() { Text = AppLocalization.Current.Get("common.cancel"), AutoSize = true };
    private readonly Button _detailsToggle = new() { Text = AppLocalization.Current.Get("player.audio.showDetails"), AutoSize = true };
    private readonly Label _roomHint = new() { Text = AppLocalization.Current.Get("player.audio.roomPreset.listeningRoomHint"), AutoSize = true, Visible = false };
    private readonly Label _statusLabel = new() { AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
    private readonly FlowLayoutPanel _heading = new() { AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
    private readonly FlowLayoutPanel _spatialDetails = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Visible = false, Margin = Padding.Empty };
    private readonly StandaloneEqualizerControl _equalizer;
    private Color _secondaryText = Color.Silver;
    private Color _accentColor = Color.DodgerBlue;
    private DspPipelineSettings _committed;
    private float _draftRoomSize;
    private float _draftDamping;
    private SchroederReverbSettings _spatialReverb = new();
    private StereoExpanderSettings _spatialExpander = new();
    private StereoRoomReflectionsSettings _spatialReflections = new();
    private bool _updating;
    private bool _previewActive;
    private bool _hasPendingChanges;

    internal event Action<DspPipelineSettings>? PreviewRequested;
    internal event Action? RestoreRequested;
    internal event Action<DspPipelineSettings>? ApplyRequested;
    internal event Action? CancelRequested;
    public event EventHandler? PreferredHeightChanged;

    internal StandaloneAudioDspControl(StandaloneEqualizerControl equalizer, DspPipelineSettings settings)
    {
        _equalizer = equalizer ?? throw new ArgumentNullException(nameof(equalizer));
        _committed = (settings ?? throw new ArgumentNullException(nameof(settings))).CreateSnapshot();
        _draftRoomSize = _committed.Reverb.RoomSize;
        _draftDamping = _committed.Reverb.Damping;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        Padding = new Padding(3, 0, 3, 2);
        BackColor = Color.FromArgb(31, 38, 47);
        ForeColor = Color.Gainsboro;
        AccessibleName = AppLocalization.Current.Get("player.audio.dspEqualizerSettingsAccessibleName");

        Controls.Add(BuildSpatialPage());
        LoadSettings(_committed);
        WireEvents();
        UpdateStatusLabel();
    }

    public void SetSharedHeaderMode(bool shared)
    {
        _heading.Visible = !shared;
    }

    internal void SetCommittedSettings(DspPipelineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _committed = settings.CreateSnapshot();
        if (!_hasPendingChanges)
            LoadSpatialValues(_committed);
        _equalizer.SetCommittedSettings(_committed.Equalizer);
    }

    internal void ResetPreviewStateFromCommitted()
    {
        if (IsDisposed || Disposing) return;
        _previewActive = false;
        _hasPendingChanges = false;
        LoadSettings(_committed);
        UpdateStatusLabel();
    }

    private Control BuildSpatialPage()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BorderStyle = BorderStyle.None, Margin = Padding.Empty, Padding = Padding.Empty };
        var contentStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = new Padding(6, 4, 6, 8)
        };
        _heading.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.audio.dspApplyTarget"), AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        var eq = new Button { Text = "EQ", AutoSize = true };
        eq.Click += (_, _) => EqualizerRequested?.Invoke();
        var close = new Button { Text = AppLocalization.Current.Get("common.close"), AutoSize = true };
        close.Click += (_, _) => CloseRequested?.Invoke();
        _heading.Controls.AddRange([eq, close]);

        var basic = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        _room.Items.AddRange(Profiles);
        _room.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index >= 0 && e.Index < _room.Items.Count && _room.Items[e.Index] is RoomChoice choice)
                TextRenderer.DrawText(e.Graphics, choice.DisplayLabel, _room.Font, e.Bounds, e.ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        };
        _room.Width = 240;
        _room.FlatStyle = FlatStyle.Flat;
        basic.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.audio.preset"), AutoSize = true, Margin = new Padding(0, 2, 0, 2) });
        basic.Controls.Add(_room);
        basic.Controls.Add(_roomHint);
        var amount = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
        amount.Controls.AddRange([new Label { Text = AppLocalization.Current.Get("player.audio.effectAmount"), AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, _amount, _amountValue]);
        basic.Controls.Add(amount);
        basic.Controls.Add(_detailsToggle);
        _detailsToggle.Text = AppLocalization.Current.Get("player.audio.showDetails");
        _detailsToggle.Margin = new Padding(0, 2, 0, 4);

        _spatialDetails.FlowDirection = FlowDirection.TopDown;
        _spatialDetails.WrapContents = false;
        _spatialDetails.Margin = new Padding(0, 2, 0, 4);
        _detailsToggle.Click += (_, _) =>
        {
            _spatialDetails.Visible = !_spatialDetails.Visible;
            _detailsToggle.Text = AppLocalization.Current.Get(_spatialDetails.Visible ? "player.audio.hideDetails" : "player.audio.showDetails");
            RaisePreferredHeightChanged();
        };
        _spatialDetails.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.audio.spatial"), AutoSize = true });
        _spatialDetails.Controls.Add(CreateDetailGroup(AppLocalization.Current.Get("player.audio.reverb"), _reverbEnabled, AppLocalization.Current.Get("player.audio.amount"), _wet, "%"));
        _spatialDetails.Controls.Add(CreateDetailGroup(AppLocalization.Current.Get("player.audio.stereoWidth"), _widthEnabled, AppLocalization.Current.Get("player.audio.width"), _width, "%"));
        _spatialDetails.Controls.Add(CreateDetailGroup(AppLocalization.Current.Get("player.audio.stereoReflections"), _reflectionsEnabled, AppLocalization.Current.Get("player.audio.amount"), _reflectionGainDb, "dB"));
        _spatialDetails.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.audio.volumeAndPositioning"), AutoSize = true });
        _spatialDetails.Controls.Add(CreateDetailGroup(AppLocalization.Current.Get("player.audio.compressor"), _compressor, AppLocalization.Current.Get("player.audio.threshold"), _threshold, "dB"));
        var ratio = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        ratio.Controls.AddRange([new Label { Text = AppLocalization.Current.Get("player.audio.ratio"), AutoSize = true }, _ratio, new Label { Text = ":1", AutoSize = true }]);
        _spatialDetails.Controls.Add(ratio);
        _spatialDetails.Controls.Add(CreateDetailGroup(AppLocalization.Current.Get("player.audio.limiter"), _limiter, AppLocalization.Current.Get("player.audio.ceiling"), _ceiling, "%"));
        _spatialDetails.Controls.Add(CreateDetailGroup(AppLocalization.Current.Get("player.audio.crossfeed"), _crossfeed, AppLocalization.Current.Get("player.audio.amount"), _crossAmount, "%"));

        var footer = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
        footer.Controls.AddRange([_applyButton, _cancelButton]);

        contentStack.Controls.AddRange([_heading, _statusLabel, basic, _spatialDetails, footer]);
        scroll.Controls.Add(contentStack);
        return scroll;
    }

    private static Control CreateDetailGroup(string title, CheckBox enabled, string valueLabel, NumericUpDown value, string unit)
    {
        var group = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 5, 0, 5) };
        enabled.Text = title;
        group.Controls.Add(enabled);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        row.Controls.AddRange([new Label { Text = valueLabel, AutoSize = true }, value, new Label { Text = unit, AutoSize = true }]);
        group.Controls.Add(row);
        return group;
    }

    private void WireEvents()
    {
        _room.SelectedIndexChanged += (_, _) =>
        {
            if (_updating || _room.SelectedItem is not RoomChoice choice) return;
            ApplyRoomPreset(choice.Id);
            UpdateRoomHint(choice.Id);
            MarkChanged();
        };
        _amount.ValueChanged += (_, _) => { _amountValue.Text = $"{_amount.Value}%"; if (!_updating) MarkChanged(); };
        foreach (CheckBox check in new[] { _reverbEnabled, _widthEnabled, _reflectionsEnabled })
            check.CheckedChanged += (_, _) =>
            {
                if (_updating) return;
                SelectCustom();
                CaptureSpatialValuesFromControls();
                MarkChanged();
            };
        foreach (NumericUpDown value in new[] { _wet, _width, _reflectionGainDb })
            value.ValueChanged += (_, _) =>
            {
                if (_updating) return;
                SelectCustom();
                CaptureSpatialValuesFromControls();
                MarkChanged();
            };
        foreach (var check in new[] { _compressor, _limiter, _crossfeed })
            check.CheckedChanged += (_, _) => { if (!_updating) MarkChanged(); };
        foreach (var value in new[] { _threshold, _ratio, _ceiling, _crossAmount })
            value.ValueChanged += (_, _) => { if (!_updating) MarkChanged(); };
        _applyButton.Click += (_, _) => ApplyDraft();
        _cancelButton.Click += (_, _) => CancelDraft();
    }

    private void ApplyRoomPreset(string id)
    {
        // Choosing "custom" is an identity choice only. Keep the current spatial
        // switches and values exactly as the user left them.
        if (id == "custom") return;

        DspPipelineSettings source = BuildSettings();
        bool enabled = id != "off";
        (float wet, float room, float damping, float width) = GetRoomProfile(id, source);
        _draftRoomSize = room;
        _draftDamping = damping;
        bool reflections = id == "listening-2ch";
        _updating = true;
        try
        {
            _reverbEnabled.Checked = enabled && id != "off";
            _wet.Value = ClampValue(_wet, wet * 100f);
            _widthEnabled.Checked = enabled && id != "off";
            _width.Value = ClampValue(_width, width * 100f);
            _reflectionsEnabled.Checked = reflections;
            _reflectionGainDb.Value = ClampValue(_reflectionGainDb, -18m);
        }
        finally { _updating = false; }
        if (id == "off")
        {
            _reverbEnabled.Checked = false;
            _widthEnabled.Checked = false;
            _reflectionsEnabled.Checked = false;
        }
        CaptureSpatialValuesFromControls();
    }

    private void MarkChanged()
    {
        _hasPendingChanges = true;
        _previewActive = true;
        UpdateStatusLabel();
        PreviewRequested?.Invoke(BuildSettings());
    }

    private void ApplyDraft()
    {
        DspPipelineSettings settings = BuildSettings();
        ApplyRequested?.Invoke(settings);
        _committed = settings.CreateSnapshot();
        _previewActive = false;
        _hasPendingChanges = false;
        UpdateStatusLabel();
        RestoreRequested?.Invoke();
    }

    private void CancelDraft()
    {
        CancelRequested?.Invoke();
        _previewActive = false;
        _hasPendingChanges = false;
        LoadSettings(_committed);
        UpdateStatusLabel();
    }

    private void UpdateStatusLabel()
    {
        if (_hasPendingChanges || _previewActive)
        {
            _statusLabel.Text = AppLocalization.Current.Get("player.audio.dspStatusPreview");
            _statusLabel.ForeColor = _accentColor;
        }
        else
        {
            _statusLabel.Text = AppLocalization.Current.Get("player.audio.dspStatusCommitted");
            _statusLabel.ForeColor = _secondaryText;
        }
    }

    private void SelectCustom()
    {
        if (_room.SelectedItem is RoomChoice current && current.Id == "custom") return;
        _updating = true;
        _room.SelectedItem = _room.Items.OfType<RoomChoice>().First(choice => choice.Id == "custom");
        _updating = false;
    }

    private DspPipelineSettings BuildSettings()
    {
        string presetId = (_room.SelectedItem as RoomChoice)?.Id ?? "custom";
        return _committed with
        {
            Compressor = _committed.Compressor with { Enabled = _compressor.Checked, ThresholdDb = (float)_threshold.Value, Ratio = (float)_ratio.Value },
            Limiter = _committed.Limiter with { Enabled = _limiter.Checked, Ceiling = (float)_ceiling.Value / 100f },
            Crossfeed = _committed.Crossfeed with { Enabled = _crossfeed.Checked, Amount = (float)_crossAmount.Value / 100f },
            SpatialPresetId = presetId,
            SpatialAmountPercent = _amount.Value,
            Reverb = _spatialReverb,
            StereoExpander = _spatialExpander,
            RoomReflections = _spatialReflections
        };
    }

    private void CaptureSpatialValuesFromControls()
    {
        _spatialReverb = _spatialReverb with
        {
            Enabled = _reverbEnabled.Checked,
            Wet = (float)(_wet.Value / 100m),
            RoomSize = _draftRoomSize,
            Damping = _draftDamping
        };
        _spatialExpander = _spatialExpander with
        {
            Enabled = _widthEnabled.Checked,
            Amount = (float)(_width.Value / 100m)
        };
        _spatialReflections = _spatialReflections with
        {
            Enabled = _reflectionsEnabled.Checked,
            LeftToRightDelayMilliseconds = 17f,
            RightToLeftDelayMilliseconds = 11f,
            Gain = (float)Math.Pow(10d, (double)_reflectionGainDb.Value / 20d)
        };
    }

    private void LoadSettings(DspPipelineSettings settings)
    {
        _updating = true;
        try
        {
            LoadSpatialValues(settings);
            _equalizer.SetCommittedSettings(settings.Equalizer);
        }
        finally { _updating = false; }
    }

    private void LoadSpatialValues(DspPipelineSettings settings)
    {
        _updating = true;
        try
        {
            _spatialReverb = settings.Reverb;
            _spatialExpander = settings.StereoExpander;
            _spatialReflections = settings.RoomReflections;
            _compressor.Checked = settings.Compressor.Enabled;
            _ratio.Value = ClampValue(_ratio, settings.Compressor.Ratio);
            _threshold.Value = ClampValue(_threshold, settings.Compressor.ThresholdDb);
            _limiter.Checked = settings.Limiter.Enabled;
            _ceiling.Value = ClampValue(_ceiling, settings.Limiter.Ceiling * 100f);
            _crossfeed.Checked = settings.Crossfeed.Enabled;
            _crossAmount.Value = ClampValue(_crossAmount, settings.Crossfeed.Amount * 100f);
            bool spatialEffectsDisabled = !settings.Reverb.Enabled
                && !settings.StereoExpander.Enabled
                && !settings.RoomReflections.Enabled;
            string id = string.IsNullOrWhiteSpace(settings.SpatialPresetId)
                ? spatialEffectsDisabled ? "off" : "custom"
                : settings.SpatialPresetId;
            _room.SelectedItem = _room.Items.OfType<RoomChoice>().FirstOrDefault(choice => choice.Id == id)
                ?? _room.Items.OfType<RoomChoice>().First(choice => choice.Id == "custom");
            UpdateRoomHint(id);
            _amount.Value = Math.Clamp(settings.SpatialAmountPercent, 0, 200);
            _amountValue.Text = $"{_amount.Value}%";
            _reverbEnabled.Checked = settings.Reverb.Enabled;
            _wet.Value = ClampValue(_wet, settings.Reverb.Wet * 100f);
            _draftRoomSize = settings.Reverb.RoomSize;
            _draftDamping = settings.Reverb.Damping;
            _widthEnabled.Checked = settings.StereoExpander.Enabled;
            _width.Value = ClampValue(_width, settings.StereoExpander.Amount * 100f);
            _reflectionsEnabled.Checked = settings.RoomReflections.Enabled;
            _reflectionGainDb.Value = ClampValue(_reflectionGainDb, 20m * (decimal)Math.Log10(Math.Max(settings.RoomReflections.Gain, 0.000001f)));
        }
        finally { _updating = false; }
    }

    private void UpdateRoomHint(string id)
    {
        _roomHint.Visible = id == "listening-2ch";
        _roomHint.Text = AppLocalization.Current.Get("player.audio.roomPreset.listeningRoomHint");
        RaisePreferredHeightChanged();
    }

    private void RaisePreferredHeightChanged()
        => PreferredHeightChanged?.Invoke(this, EventArgs.Empty);

    internal static (float Wet, float RoomSize, float Damping, float Width) GetRoomProfile(string id, DspPipelineSettings current)
    {
        var profile = Profiles.FirstOrDefault(p => p.Id == id);
        return profile is not null && id is not "custom" and not "off"
            ? (profile.Wet, profile.Room, profile.Damping, profile.Width)
            : (current.Reverb.Wet, current.Reverb.RoomSize, current.Reverb.Damping, current.StereoExpander.Amount);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible && IsHandleCreated && (_previewActive || _hasPendingChanges)) CancelDraft();
    }

    public void ApplyPalette(Color background, Color primaryText, Color secondaryText, Color accent, bool highContrast)
    {
        _secondaryText = secondaryText;
        _accentColor = accent;
        BackColor = background;
        ForeColor = primaryText;
        ApplyPaletteToChildren(this, background, primaryText, secondaryText, accent, highContrast);
        UpdateStatusLabel();
        _equalizer.ApplyPalette(background, primaryText, secondaryText, accent, highContrast);
    }

    private static void ApplyPaletteToChildren(Control parent, Color background, Color primaryText, Color secondaryText, Color accent, bool highContrast)
    {
        foreach (Control child in parent.Controls)
        {
            child.BackColor = background;
            if (child is MidFD.MediaThemedComboBox themed)
                themed.ApplyPalette(ControlPaint.Dark(background, 0.08f), primaryText, secondaryText, accent, highContrast);
            else if (child is Label label) label.ForeColor = label.Text.Contains("2ch", StringComparison.Ordinal) ? secondaryText : primaryText;
            else if (child is CheckBox or ComboBox or TrackBar or NumericUpDown) child.ForeColor = primaryText;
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

    private static NumericUpDown Number(decimal minimum, decimal maximum, decimal increment)
        => new() { BorderStyle = BorderStyle.None, Minimum = minimum, Maximum = maximum, Increment = increment, Width = 54, TextAlign = HorizontalAlignment.Right, Margin = new Padding(2, 1, 0, 0) };

    private static decimal ClampValue(NumericUpDown input, float value)
        => Math.Clamp((decimal)value, input.Minimum, input.Maximum);

    private static decimal ClampValue(NumericUpDown input, decimal value)
        => Math.Clamp(value, input.Minimum, input.Maximum);

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = proposedSize.Width > 0 ? proposedSize.Width : Math.Max(560, Width);
        return new Size(width, GetPreferredHeight(width));
    }

    public int GetPreferredHeight(int availableWidth)
    {
        return 420;
    }
}
