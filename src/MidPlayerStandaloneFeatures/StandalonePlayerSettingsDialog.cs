using MidFD.Configuration;
using MidFD.Localization;
using MidFD.StandaloneAudio;
using MidFD.StandaloneMidi;

namespace MidFD.Standalone;

internal sealed class StandalonePlayerSettingsDialog : Form
{
    private sealed record MidiOutputChoice(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AudioOutputCoordinator _audioOutput;
    private readonly bool _previewAvailable;
    private readonly bool _hostedEditor;
    private readonly bool _embeddedEditor;
    private readonly Func<AudioDspPreviewActions>? _previewActionsFactory;
    private StandalonePlayerSettings _working;
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, SplitterDistance = 175, FixedPanel = FixedPanel.Panel1 };
    private readonly ListBox _categories = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Dictionary<string, Control> _pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _categoryKeysByLabel = new(StringComparer.Ordinal);
    private Control? _hostedVideoSettingsSupplement;
    private bool _embeddedViewShown;
    private bool _attachingSettingsPage;
    private bool _resizingSettingsPage;
    private Control? _lastResizedSettingsPage;
    private int _lastResizedAvailableWidth;
    private int _lastResizedDeviceDpi;
    private int _lastResizedWorkingAreaWidth;
    private readonly ToolTip _pathToolTip = new();

    private readonly CheckBox _autoPlay = Check(AppLocalization.Current.Get("player.settings.autoPlayOnOpen"));
    private readonly CheckBox _restoreBounds = Check(AppLocalization.Current.Get("player.settings.restoreWindowBounds"));
    private readonly NumericUpDown _startupWidth = Number(560, 10000, 1000, 100);
    private readonly NumericUpDown _startupHeight = Number(320, 10000, 600, 100);
    private readonly CheckBox _rememberRecent = Check(AppLocalization.Current.Get("player.settings.rememberRecentFiles"));
    private readonly CheckBox _rememberPosition = Check(AppLocalization.Current.Get("player.settings.rememberPlaybackPosition"));
    private readonly CheckBox _playlistOpen = Check(AppLocalization.Current.Get("player.settings.openPlaylistOnStart"));
    private readonly CheckBox _centralClick = Check(AppLocalization.Current.Get("player.settings.centralClickPlayback"));
    private readonly CheckBox _wheelVolume = Check(AppLocalization.Current.Get("player.settings.centralWheelVolume"));
    private readonly CheckBox _doubleClickFullscreen = Check(AppLocalization.Current.Get("player.settings.centralDoubleClickFullscreen"));
    private readonly NumericUpDown _fitWidth = Number(320, 10000, 1920, 100);
    private readonly NumericUpDown _fitHeight = Number(240, 10000, 1080, 100);
    private readonly CheckBox _openVideosFullscreen = Check(AppLocalization.Current.Get("player.settings.openVideosFullscreen"));
    private readonly NumericUpDown _seekSeconds = Number(1, 600, 10, 1);
    private readonly NumericUpDown _skipSeconds = Number(0, 3600, 0, 1);
    private readonly TextBox _frameFolder = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _volume = Number(0, 100, 80, 1);
    private readonly ComboBox _replayGain = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 112 };
    private readonly Label _audioSummary = new() { AutoSize = true };
    private readonly ComboBox _midiOutput = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _midiEncoding = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ListBox _soundFonts = CreateSoundFontList();
    private readonly ListBox _sfzFiles = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly CheckBox _slideshowEnabled = Check(AppLocalization.Current.Get("player.settings.slideshowEnabled"));
    private readonly NumericUpDown _slideshowInterval = Number(1, 3600, 5, 1);
    private readonly ListBox _susiePlugins = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly CheckBox _susiePluginEnabled = Check(AppLocalization.Current.Get("player.settings.selectedPluginEnabled"));
    private readonly ComboBox _susieExtension = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly ComboBox _susieDecoder = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly CheckBox _disableStandardDecoder = Check(AppLocalization.Current.Get("player.settings.disableStandardDecoder"));
    private readonly Label _susieStatus = new() { AutoSize = true };
    private string? _midiSelectionKey;
    private string? _editedAudioDeviceId;
    private bool _editedExclusive;
    private int _editedLatency;
    private MidFD.StandaloneAudio.Dsp.DspPipelineSettings _editedDsp;
    private SusiePluginSettings _susie;
    private bool _refreshingSusieControls;
    private FlowLayoutPanel? _buttons;

    public StandalonePlayerSettings Result { get; private set; }

    public StandalonePlayerSettingsDialog(ImageViewerSettings inherited, StandalonePlayerSettings settings,
        AudioOutputCoordinator audioOutput, string? initialCategory = null, bool previewAvailable = true,
        Func<AudioDspPreviewActions>? previewActionsFactory = null,
        bool hostedEditor = false, bool embeddedEditor = false)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        ArgumentNullException.ThrowIfNull(settings);
        _audioOutput = audioOutput ?? throw new ArgumentNullException(nameof(audioOutput));
        _previewAvailable = previewAvailable;
        _hostedEditor = hostedEditor;
        _embeddedEditor = embeddedEditor;
        _previewActionsFactory = previewActionsFactory;
        _working = settings with
        {
            RecentFiles = settings.RecentFiles.ToList(),
            PlaybackPositionsSeconds = new Dictionary<string, double>(settings.PlaybackPositionsSeconds, StringComparer.OrdinalIgnoreCase),
            SoundFontPaths = settings.SoundFontPaths.ToList(),
            SfzPaths = settings.SfzPaths.ToList(),
            SusiePlugins = settings.SusiePlugins.Clone()
        };
        Result = _working;
        _editedAudioDeviceId = settings.AudioDeviceId;
        _editedExclusive = settings.AudioExclusiveMode;
        _editedLatency = settings.AudioLatencyMilliseconds;
        _editedDsp = settings.DspSettings;
        _susie = settings.SusiePlugins.Clone();
        _midiSelectionKey = settings.MidiOutputSelection;
        _midiOutput.SelectedIndexChanged += (_, _) =>
        {
            if (_midiOutput.SelectedItem is MidiOutputChoice choice)
            {
                _midiSelectionKey = choice.Key;
                _pathToolTip.SetToolTip(_midiOutput, choice.Label);
            }
        };

        Text = AppLocalization.Current.Get("player.settings.title");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        ShowInTaskbar = false;
        MinimumSize = new Size(640, 440);
        ClientSize = new Size(760, 540);

        _split.Panel1.Controls.Add(_categories);
        _split.Panel2.Controls.Add(_pageHost);
        Controls.Add(_split);
        _buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
            WrapContents = false
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = AppLocalization.Current.Get("common.cancel"), DialogResult = DialogResult.Cancel, Width = 90 };
        _buttons.Controls.Add(ok);
        _buttons.Controls.Add(cancel);
        Controls.Add(_buttons);
        _split.BringToFront();
        AcceptButton = ok;
        CancelButton = cancel;

        _replayGain.Items.AddRange([
            AppLocalization.Current.Get("player.settings.replayGain.off"),
            AppLocalization.Current.Get("player.settings.replayGain.track"),
            AppLocalization.Current.Get("player.settings.replayGain.album")]);
        _midiEncoding.Items.AddRange([
            AppLocalization.Current.Get("player.settings.midiEncoding.auto"),
            "UTF-8",
            "CP932"]);
        if (!(_hostedEditor && _embeddedEditor))
        {
        _pages["player"] = BuildPlayerPage();
        _pages["input"] = BuildInputPage();
        _pages["audio"] = BuildAudioPage();
        _pages["MIDI"] = BuildMidiPage();
        _pages["Playlist"] = BuildPlaylistPage();
        }
        if (!_hostedEditor)
        {
            _pages["image-video"] = BuildImageVideoPage();
            _pages["Susie"] = BuildSusiePage();
        }
        (string Key, string Label)[] categories = _hostedEditor
            ? [
                ("player", AppLocalization.Current.Get("player.settings.category.player")),
                ("video", AppLocalization.Current.Get("player.settings.video")),
                ("input", AppLocalization.Current.Get("player.settings.category.input")),
                ("audio", AppLocalization.Current.Get("player.settings.category.audio")),
                ("MIDI", "MIDI"),
                ("Playlist", "Playlist")]
            : [
                ("player", AppLocalization.Current.Get("player.settings.category.player")),
                ("input", AppLocalization.Current.Get("player.settings.category.input")),
                ("image-video", AppLocalization.Current.Get("player.settings.category.imageVideo")),
                ("audio", AppLocalization.Current.Get("player.settings.category.audio")),
                ("MIDI", "MIDI"),
                ("Playlist", "Playlist"),
                ("Susie", "Susie")];
        foreach ((string key, string label) in categories)
        {
            _categoryKeysByLabel[label] = key;
            _categories.Items.Add(label);
        }
        _categories.SelectedIndexChanged += (_, _) => ShowSelectedPage();
        string? initialCategoryKey = initialCategory;
        int initialCategoryIndex = initialCategoryKey is null
            ? -1
            : Array.FindIndex(categories, item => item.Key == initialCategoryKey);
        _categories.SelectedIndex = initialCategoryIndex >= 0 ? initialCategoryIndex : 0;
        _split.Panel1Collapsed = _hostedEditor && _embeddedEditor;
        LoadSettingsIntoControls(settings);
        _susiePlugins.SelectedIndexChanged += (_, _) => UpdateSelectedPlugin();
        _susiePluginEnabled.CheckedChanged += (_, _) => SetSelectedPluginEnabled();
        _susieExtension.SelectedIndexChanged += (_, _) => RefreshSusieDecoderChoices();
        _susieDecoder.SelectedIndexChanged += (_, _) => SaveSusieDecoderChoice();
        _disableStandardDecoder.CheckedChanged += (_, _) => SaveSusieDecoderChoice();
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK) Result = BuildResult();
        };
        Disposed += (_, _) =>
        {
            _pathToolTip.Dispose();
            foreach (Control page in _pages.Values) if (!page.IsDisposed) page.Dispose();
            foreach (Control c in new Control[] { _autoPlay, _restoreBounds, _startupWidth, _startupHeight, _rememberRecent, _rememberPosition, _playlistOpen, _centralClick, _wheelVolume, _doubleClickFullscreen, _fitWidth, _fitHeight, _openVideosFullscreen, _seekSeconds, _skipSeconds, _frameFolder, _volume, _replayGain, _audioSummary, _midiOutput, _midiEncoding, _soundFonts, _sfzFiles, _slideshowEnabled, _slideshowInterval, _susiePlugins, _susiePluginEnabled, _susieExtension, _susieDecoder, _disableStandardDecoder, _susieStatus })
                if (c.Parent == null && !c.IsDisposed) c.Dispose();
        };
        if (_embeddedEditor)
        {
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            Dock = DockStyle.Fill;
            _buttons.Visible = false;
            AcceptButton = null;
            CancelButton = null;
        }
    }

    internal StandalonePlayerSettings BuildEditorResult() => BuildResult();

    internal void ShowEmbeddedEditor(string? categoryKey = null)
    {
        if (!_embeddedEditor) throw new InvalidOperationException("The settings editor is not embedded.");
        if (!string.IsNullOrWhiteSpace(categoryKey))
        {
            int categoryIndex = -1;
            for (int index = 0; index < _categories.Items.Count; index++)
            {
                if (_categories.Items[index] is string label
                    && _categoryKeysByLabel.TryGetValue(label, out string? key)
                    && string.Equals(key, categoryKey, StringComparison.Ordinal))
                {
                    categoryIndex = index;
                    break;
                }
            }
            if (categoryIndex >= 0) _categories.SelectedIndex = categoryIndex;
        }
        _embeddedViewShown = true;
        ShowSelectedPage();
        Show();
    }

    internal IReadOnlyDictionary<string, Control> GetEmbeddedSettingsSections()
    {
        if (!_hostedEditor || !_embeddedEditor)
            throw new InvalidOperationException("Combined settings sections are only available to the hosted editor.");

        string[] categoryKeys = ["player", "video", "input", "audio", "MIDI", "Playlist"];
        var sections = new Dictionary<string, Control>(StringComparer.Ordinal);
        foreach (string categoryKey in categoryKeys)
        {
            if (!_pages.TryGetValue(categoryKey, out Control? page))
            {
                page = CreateSettingsPage(categoryKey);
                if (page is null) continue;
                _pages.Add(categoryKey, page);
            }

            if (ReferenceEquals(page.Parent, _pageHost))
                _pageHost.Controls.Remove(page);
            page.Dock = DockStyle.Top;
            if (page is ScrollableControl scrollable)
            {
                scrollable.AutoScroll = false;
                scrollable.AutoScrollMinSize = Size.Empty;
            }
            page.Width = Math.Max(320, _pageHost.ClientSize.Width);
            page.PerformLayout();
            sections[categoryKey] = page;
        }
        return sections;
    }

    internal void AttachHostedVideoSettings(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (!_hostedEditor || !_embeddedEditor)
            throw new InvalidOperationException("Hosted video settings can only be attached to the embedded editor.");
        if (_hostedVideoSettingsSupplement is not null && !ReferenceEquals(_hostedVideoSettingsSupplement, control))
            throw new InvalidOperationException("Hosted video settings have already been attached.");

        _hostedVideoSettingsSupplement = control;
        if (_pages.TryGetValue("video", out Control? page) && page is Panel panel
            && !control.IsDisposed && !ReferenceEquals(control.Parent, panel))
        {
            control.Dock = DockStyle.Top;
            panel.Controls.Add(control);
        }
    }

    internal void ReplaceEditorSettings(StandalonePlayerSettings settings)
    {
        _working = settings with
        {
            RecentFiles = settings.RecentFiles.ToList(),
            PlaybackPositionsSeconds = new Dictionary<string, double>(settings.PlaybackPositionsSeconds, StringComparer.OrdinalIgnoreCase),
            SoundFontPaths = settings.SoundFontPaths.ToList(),
            SfzPaths = settings.SfzPaths.ToList(),
            SusiePlugins = settings.SusiePlugins.Clone()
        };
        _editedAudioDeviceId = settings.AudioDeviceId;
        _editedExclusive = settings.AudioExclusiveMode;
        _editedLatency = settings.AudioLatencyMilliseconds;
        _editedDsp = settings.DspSettings;
        _susie = settings.SusiePlugins.Clone();
        _midiSelectionKey = settings.MidiOutputSelection;
        LoadSettingsIntoControls(settings);
    }

    private Control BuildPlayerPage()
    {
        var startupSize = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 4,
            Dock = DockStyle.Top,
            Padding = new Padding(8)
        };
        startupSize.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        startupSize.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        startupSize.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        startupSize.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        startupSize.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.startupWidth"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        startupSize.Controls.Add(_startupWidth, 1, 0);
        startupSize.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.height"), AutoSize = true, Anchor = AnchorStyles.Left }, 2, 0);
        startupSize.Controls.Add(_startupHeight, 3, 0);
        var sections = new List<Control>();
        sections.AddRange(Group(AppLocalization.Current.Get("player.settings.basic"), _autoPlay, _restoreBounds, _rememberRecent, _rememberPosition));
        sections.AddRange(Group(AppLocalization.Current.Get("player.settings.startupSize"), startupSize));
        sections.AddRange(Group(AppLocalization.Current.Get("player.settings.startupPlaylist"), _playlistOpen));
        return NewPage(sections.ToArray());
    }

    private Control BuildHostedVideoPage()
    {
        var playback = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            Dock = DockStyle.Top,
            Padding = new Padding(8)
        };
        playback.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        playback.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        playback.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.seekSeconds"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        playback.Controls.Add(_seekSeconds, 1, 0);
        playback.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.skipBeginningSeconds"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        playback.Controls.Add(_skipSeconds, 1, 1);

        var controls = new List<Control>
        {
            playback,
            _openVideosFullscreen,
            new Label { Text = AppLocalization.Current.Get("player.settings.openVideoFullscreenDescription"), AutoSize = true, Margin = new Padding(8, 0, 8, 6) }
        };
        if (_hostedVideoSettingsSupplement is not null)
            controls.Add(_hostedVideoSettingsSupplement);

        return NewPage(
            [
                .. Group(AppLocalization.Current.Get("player.settings.video"), controls.ToArray()),
                .. Group(AppLocalization.Current.Get("player.settings.frameSaveFolder"), BuildFrameFolderControl())
            ]);
    }

    private Control BuildInputPage()
        => NewPage(Group(AppLocalization.Current.Get("player.settings.centralSurface"), _centralClick, _wheelVolume, _doubleClickFullscreen,
            new Label
            {
                Text = AppLocalization.Current.Get(_hostedEditor
                    ? "player.settings.inputHelpHosted"
                    : "player.settings.inputHelpStandalone"),
                AutoSize = true,
            },
            new Label { Text = AppLocalization.Current.Get("player.settings.inputHelpAudioMidi"), AutoSize = true }));

    private Control BuildImageVideoPage()
    {
        var fit = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Top, Padding = new Padding(8) };
        fit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fit.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.initialMaxWidth"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        fit.Controls.Add(_fitWidth, 1, 0);
        fit.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.maxHeight"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        fit.Controls.Add(_fitHeight, 1, 1);
        var video = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Top, Padding = new Padding(8) };
        video.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        video.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        video.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        video.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.seekSeconds"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        video.Controls.Add(_seekSeconds, 1, 0);
        video.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.skipBeginningSeconds"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        video.Controls.Add(_skipSeconds, 1, 1);
        Control[] videoGroup = Group(AppLocalization.Current.Get("player.settings.video"), video, _openVideosFullscreen,
            new Label { Text = AppLocalization.Current.Get("player.settings.openVideoFullscreenDescription"), AutoSize = true });
        return NewPage(
            [
                .. Group(AppLocalization.Current.Get("player.settings.initialImageView"), fit),
                .. videoGroup,
                .. Group(AppLocalization.Current.Get("player.settings.frameSaveFolder"), BuildFrameFolderControl())
            ]);
    }

    private Control BuildFrameFolderControl()
    {
        var folder = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Padding = new Padding(8) };
        folder.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folder.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var browse = new Button { Text = AppLocalization.Current.Get("common.browseEllipsis"), AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog();
            if (Directory.Exists(_frameFolder.Text)) dialog.SelectedPath = _frameFolder.Text;
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK) _frameFolder.Text = dialog.SelectedPath;
        };
        folder.Controls.Add(_frameFolder, 0, 0);
        folder.Controls.Add(browse, 1, 0);
        return folder;
    }

    private Control BuildAudioPage()
    {
        var audioRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Padding = new Padding(8)
        };
        audioRow.Controls.AddRange([
            new Label { Text = AppLocalization.Current.Get("player.settings.volumePercent"), AutoSize = true, Padding = new Padding(0, 5, 0, 0) },
            _volume,
            new Label { Text = "ReplayGain", AutoSize = true, Padding = new Padding(10, 5, 0, 0) },
            _replayGain
        ]);
        var outputButton = new Button { Text = AppLocalization.Current.Get("player.settings.outputEffectsSettings"), AutoSize = true };
        outputButton.Click += (_, _) => EditAudioOptions();
        return NewPage(
            [
                .. Group(AppLocalization.Current.Get("player.settings.commonVolumeReplayGain"), audioRow),
                .. Group(AppLocalization.Current.Get("player.settings.audioQualityOutput"), _audioSummary, outputButton,
                    new Label { Text = AppLocalization.Current.Get("player.settings.audioApplyDescription"), AutoSize = true })
            ]);
    }

    private Control BuildMidiPage()
    {
        var outputRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(8) };
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outputRow.Controls.Add(new Label { Text = AppLocalization.Current.Get("player.settings.selectedMidiOutput"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        outputRow.Controls.Add(_midiOutput, 1, 0);
        return NewPage(
            [
                .. Group(AppLocalization.Current.Get("player.settings.midiOutput"), outputRow),
                .. Group(AppLocalization.Current.Get("player.settings.lyricsEncoding"), _midiEncoding),
                .. Group("SoundFont 2", BuildFileListPanel(_soundFonts, AddSoundFonts, RemoveSoundFont)),
                .. Group("SFZ", BuildFileListPanel(_sfzFiles, AddSfzFiles, RemoveSfzFile))
            ]);
    }

    private Control BuildPlaylistPage()
        => NewPage(
            [
                .. Group(AppLocalization.Current.Get("player.settings.imageSlideshow"), _slideshowEnabled,
                    new Label { Text = AppLocalization.Current.Get("player.settings.switchIntervalSeconds"), AutoSize = true }, _slideshowInterval),
                .. Group(AppLocalization.Current.Get("player.settings.startup"), new Label { Text = AppLocalization.Current.Get("player.settings.startupPlaylistSharedSetting"), AutoSize = true })
            ]);

    private Control BuildSusiePage()
    {
        var listButtons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        var add = new Button { Text = AppLocalization.Current.Get("player.settings.addPlugin"), AutoSize = true };
        var remove = new Button { Text = AppLocalization.Current.Get("common.remove"), AutoSize = true };
        var up = new Button { Text = AppLocalization.Current.Get("player.settings.movePriorityUp"), AutoSize = true };
        var down = new Button { Text = AppLocalization.Current.Get("player.settings.movePriorityDown"), AutoSize = true };
        add.Click += async (_, _) => await AddSusiePluginsAsync();
        remove.Click += (_, _) => RemoveSelectedPlugin();
        up.Click += (_, _) => MoveSelectedPlugin(-1);
        down.Click += (_, _) => MoveSelectedPlugin(1);
        listButtons.Controls.AddRange([add, remove, up, down]);
        var listLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, Padding = new Padding(8) };
        listLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _susiePlugins.Height = 140;
        listLayout.Controls.Add(_susiePlugins, 0, 0);
        listLayout.SetColumnSpan(_susiePlugins, 2);
        listLayout.Controls.Add(listButtons, 0, 1);
        listLayout.Controls.Add(_susiePluginEnabled, 1, 1);
        var decoderRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(8) };
        var extensionInput = new TextBox { Width = 90, PlaceholderText = ".ext" };
        var addExtension = new Button { Text = AppLocalization.Current.Get("player.settings.addExtension"), AutoSize = true };
        addExtension.Click += (_, _) => AddSusieExtension(extensionInput.Text);
        decoderRow.Controls.AddRange([new Label { Text = AppLocalization.Current.Get("player.settings.extension"), AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, _susieExtension, extensionInput, addExtension,
            new Label { Text = "Decoder", AutoSize = true, Padding = new Padding(8, 6, 0, 0) }, _susieDecoder, _disableStandardDecoder]);
        Control[] pluginGroup = Group(AppLocalization.Current.Get("player.settings.pluginListPriority"), listLayout);
        Control[] decoderGroup = Group(AppLocalization.Current.Get("player.settings.decoderByExtension"), decoderRow);
        RefreshSusiePluginList();
        RefreshSusieExtensions();
        return NewPage([.. pluginGroup, .. decoderGroup, _susieStatus]);
    }

    private void LoadSettingsIntoControls(StandalonePlayerSettings settings)
    {
        _autoPlay.Checked = settings.AutoPlayOnOpen;
        _restoreBounds.Checked = settings.RestoreWindowBounds;
        _startupWidth.Value = Math.Clamp(settings.StartupWindowWidth, (int)_startupWidth.Minimum, (int)_startupWidth.Maximum);
        _startupHeight.Value = Math.Clamp(settings.StartupWindowHeight, (int)_startupHeight.Minimum, (int)_startupHeight.Maximum);
        _rememberRecent.Checked = settings.RememberRecentFiles;
        _rememberPosition.Checked = settings.RememberPlaybackPosition;
        _playlistOpen.Checked = settings.PlaylistOpen;
        _centralClick.Checked = settings.CentralClickTogglesPlayback;
        _wheelVolume.Checked = settings.WheelChangesVolume;
        _doubleClickFullscreen.Checked = settings.DoubleClickTogglesFullscreen;
        _fitWidth.Value = Math.Clamp(settings.ImageFitLimitWidth, (int)_fitWidth.Minimum, (int)_fitWidth.Maximum);
        _fitHeight.Value = Math.Clamp(settings.ImageFitLimitHeight, (int)_fitHeight.Minimum, (int)_fitHeight.Maximum);
        _openVideosFullscreen.Checked = settings.OpenVideosFullscreen;
        _seekSeconds.Value = Math.Clamp(settings.VideoSeekStepSeconds, (int)_seekSeconds.Minimum, (int)_seekSeconds.Maximum);
        _skipSeconds.Value = Math.Clamp(settings.VideoSkipSeconds, (int)_skipSeconds.Minimum, (int)_skipSeconds.Maximum);
        _frameFolder.Text = settings.FrameSaveDirectory ?? string.Empty;
        _volume.Value = Math.Clamp(settings.CommonVolumePercent, (int)_volume.Minimum, (int)_volume.Maximum);
        _replayGain.SelectedIndex = settings.ReplayGainMode switch
        {
            MidFD.StandaloneAudio.ReplayGainMode.Track => 1,
            MidFD.StandaloneAudio.ReplayGainMode.Album => 2,
            _ => 0
        };
        _audioSummary.Text = DescribeAudioOutput(settings);
        _midiEncoding.SelectedIndex = settings.MidiTextEncoding switch
        {
            MidiTextEncodingMode.Utf8 => 1,
            MidiTextEncodingMode.Cp932 => 2,
            _ => 0
        };
        _slideshowEnabled.Checked = settings.SlideshowEnabled;
        _slideshowInterval.Value = Math.Clamp(settings.SlideshowIntervalSeconds, (int)_slideshowInterval.Minimum, (int)_slideshowInterval.Maximum);
        RefreshMidiLists(settings);
        RefreshSusiePluginList();
        RefreshSusieExtensions();
    }

    private StandalonePlayerSettings BuildResult()
    {
        _susie.Normalize();
        return _working with
        {
            AutoPlayOnOpen = _autoPlay.Checked,
            RestoreWindowBounds = _restoreBounds.Checked,
            StartupWindowWidth = (int)_startupWidth.Value,
            StartupWindowHeight = (int)_startupHeight.Value,
            RememberRecentFiles = _rememberRecent.Checked,
            RememberPlaybackPosition = _rememberPosition.Checked,
            PlaylistOpen = _playlistOpen.Checked,
            CentralClickTogglesPlayback = _centralClick.Checked,
            WheelChangesVolume = _wheelVolume.Checked,
            DoubleClickTogglesFullscreen = _doubleClickFullscreen.Checked,
            OverrideImageFitLimits = _hostedEditor ? _working.OverrideImageFitLimits : true,
            ImageFitLimitWidth = (int)_fitWidth.Value,
            ImageFitLimitHeight = (int)_fitHeight.Value,
            OverrideVideoSeekSettings = _hostedEditor ? _working.OverrideVideoSeekSettings : true,
            OpenVideosFullscreen = _openVideosFullscreen.Checked,
            VideoSeekStepSeconds = (int)_seekSeconds.Value,
            VideoSkipSeconds = (int)_skipSeconds.Value,
            FrameSaveDirectory = string.IsNullOrWhiteSpace(_frameFolder.Text) ? null : Path.GetFullPath(_frameFolder.Text.Trim()),
            CommonVolumePercent = (int)_volume.Value,
            ReplayGainMode = _replayGain.SelectedIndex switch
            {
                1 => MidFD.StandaloneAudio.ReplayGainMode.Track,
                2 => MidFD.StandaloneAudio.ReplayGainMode.Album,
                _ => MidFD.StandaloneAudio.ReplayGainMode.Off
            },
            AudioDeviceId = _editedAudioDeviceId,
            AudioExclusiveMode = _editedExclusive,
            AudioLatencyMilliseconds = _editedLatency,
            DspSettings = _editedDsp,
            MidiOutputSelection = _midiSelectionKey ?? "system-default",
            SoundFontPaths = _soundFonts.Items.Cast<string>().ToList(),
            SfzPaths = _sfzFiles.Items.Cast<string>().ToList(),
            MidiTextEncoding = _midiEncoding.SelectedIndex switch
            {
                1 => MidiTextEncodingMode.Utf8,
                2 => MidiTextEncodingMode.Cp932,
                _ => MidiTextEncodingMode.Automatic
            },
            SlideshowEnabled = _slideshowEnabled.Checked,
            SlideshowIntervalSeconds = (int)_slideshowInterval.Value,
            SusieOverrideEnabled = _hostedEditor ? _working.SusieOverrideEnabled : true,
            SusiePlugins = _susie.Clone()
        };
    }

    private void EditAudioOptions()
    {
        using var dialog = new AudioOptionsDialog(
            _audioOutput,
            _editedAudioDeviceId,
            _editedExclusive,
            _editedLatency,
            _editedDsp,
            AudioOptionsDialog.InitialPage.Output,
            _previewAvailable,
            _previewActionsFactory?.Invoke(), outputOnly: false);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _editedAudioDeviceId = dialog.DeviceId;
        _editedExclusive = dialog.UseExclusiveMode;
        _editedLatency = dialog.LatencyMilliseconds;
        _editedDsp = dialog.DspSettings;
        _audioSummary.Text = DescribeAudioOutput(_working with
        {
            AudioDeviceId = _editedAudioDeviceId,
            AudioExclusiveMode = _editedExclusive,
            AudioLatencyMilliseconds = _editedLatency
        });
    }

    private string DescribeAudioOutput(StandalonePlayerSettings settings)
    {
        string device = AppLocalization.Current.Get("player.audio.defaultDevice");
        if (!string.IsNullOrWhiteSpace(settings.AudioDeviceId))
        {
            try
            {
                device = _audioOutput.EnumerateDevices().FirstOrDefault(item => item.Id == settings.AudioDeviceId)?.Name
                    ?? settings.AudioDeviceId;
            }
            catch { device = settings.AudioDeviceId; }
        }
        return AppLocalization.Current.Format("player.settings.audioOutputSummary", device,
            AppLocalization.Current.Get(settings.AudioExclusiveMode ? "player.audio.exclusive" : "player.audio.shared"),
            settings.AudioLatencyMilliseconds, settings.CommonVolumePercent);
    }

    private void RefreshMidiLists(StandalonePlayerSettings settings)
    {
        _soundFonts.Items.Clear();
        foreach (string path in settings.SoundFontPaths) _soundFonts.Items.Add(path);
        UpdateListHorizontalExtent(_soundFonts);
        _sfzFiles.Items.Clear();
        foreach (string path in settings.SfzPaths) _sfzFiles.Items.Add(path);
        UpdateListHorizontalExtent(_sfzFiles);
        RefreshMidiOutputChoices();
    }

    private void RefreshMidiOutputChoices()
    {
        _midiOutput.Items.Clear();
        _midiOutput.Items.Add(new MidiOutputChoice("system-default", AppLocalization.Current.Get("player.settings.midiOutputSystemDefault")));
        foreach (MidiOutputDevice device in MidiPlaybackSession.EnumerateMidiOutputs())
            _midiOutput.Items.Add(new MidiOutputChoice($"device:{device.Name}", device.Name));
        foreach (string path in _soundFonts.Items.Cast<string>())
            _midiOutput.Items.Add(new MidiOutputChoice($"sf2:{path}", AppLocalization.Current.Format("player.settings.soundFontChoice", path)));
        foreach (string path in _sfzFiles.Items.Cast<string>())
            _midiOutput.Items.Add(new MidiOutputChoice($"sfz:{path}", AppLocalization.Current.Format("player.settings.sfzChoice", path)));
        int selected = 0;
        for (int index = 0; index < _midiOutput.Items.Count; index++)
            if (_midiOutput.Items[index] is MidiOutputChoice choice && choice.Key == _midiSelectionKey) selected = index;
        _midiOutput.SelectedIndex = selected;
        MidiOutputChoice? current = _midiOutput.SelectedItem as MidiOutputChoice;
        if (current is not null) _midiSelectionKey = current.Key;
        int widest = _midiOutput.Items.Cast<object>()
            .Select(item => TextRenderer.MeasureText(item.ToString() ?? string.Empty, _midiOutput.Font).Width + 28)
            .DefaultIfEmpty(_midiOutput.Width)
            .Max();
        int screenLimit = Math.Max(_midiOutput.Width, Screen.FromControl(this).WorkingArea.Width - 48);
        _midiOutput.DropDownWidth = Math.Min(Math.Max(_midiOutput.Width, widest), screenLimit);
        _pathToolTip.SetToolTip(_midiOutput, current?.Label ?? string.Empty);
    }

    private void AddSoundFonts()
    {
        AddMidiFiles(AppLocalization.Current.Get("player.settings.soundFontFilter"), _soundFonts, [".sf2"]);
        UpdateListHorizontalExtent(_soundFonts);
        RefreshMidiOutputChoices();
    }

    private void AddSfzFiles()
    {
        AddMidiFiles(AppLocalization.Current.Get("player.settings.sfzFilter"), _sfzFiles, [".sfz"]);
        UpdateListHorizontalExtent(_sfzFiles);
        RefreshMidiOutputChoices();
    }

    private void RemoveSoundFont()
    {
        if (!RemoveSelectedSoundFonts(_soundFonts)) return;
        UpdateListHorizontalExtent(_soundFonts);
        RefreshMidiOutputChoices();
    }

    internal static ListBox CreateSoundFontList()
        => new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true,
            SelectionMode = SelectionMode.MultiExtended };

    internal static bool RemoveSelectedSoundFonts(ListBox list)
    {
        ArgumentNullException.ThrowIfNull(list);
        int[] selectedIndices = list.SelectedIndices.Cast<int>().OrderByDescending(index => index).ToArray();
        foreach (int index in selectedIndices) list.Items.RemoveAt(index);
        return selectedIndices.Length > 0;
    }

    private void RemoveSfzFile()
    {
        RemoveSelectedMidiFile(_sfzFiles);
        UpdateListHorizontalExtent(_sfzFiles);
        RefreshMidiOutputChoices();
    }

    private static Control BuildFileListPanel(ListBox list, Action addAction, Action removeAction)
    {
        list.Height = 72;
        var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, Padding = new Padding(8) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(list, 0, 0);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        var add = new Button { Text = AppLocalization.Current.Get("player.settings.addMultiple"), AutoSize = true };
        var remove = new Button { Text = AppLocalization.Current.Get("player.settings.removeSelected"), AutoSize = true };
        add.Click += (_, _) => addAction();
        remove.Click += (_, _) => removeAction();
        buttons.Controls.AddRange([add, remove]);
        root.Controls.Add(buttons, 0, 1);
        return root;
    }

    private static void AddMidiFiles(string filter, ListBox target, string[] extensions)
    {
        using var dialog = new OpenFileDialog { Filter = filter, Multiselect = true, CheckFileExists = true, Title = AppLocalization.Current.Get("player.settings.addMidiSource") };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        foreach (string path in dialog.FileNames.Select(Path.GetFullPath))
            if (extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
                && !target.Items.Cast<string>().Contains(path, StringComparer.OrdinalIgnoreCase)) target.Items.Add(path);
    }

    private static void RemoveSelectedMidiFile(ListBox list)
    {
        if (list.SelectedIndex >= 0) list.Items.RemoveAt(list.SelectedIndex);
    }

    private static void UpdateListHorizontalExtent(ListBox list)
    {
        list.HorizontalExtent = list.Items.Cast<object>()
            .Select(item => TextRenderer.MeasureText(item.ToString() ?? string.Empty, list.Font).Width + 12)
            .DefaultIfEmpty(0)
            .Max();
    }

    private async Task AddSusiePluginsAsync()
    {
        using var dialog = new OpenFileDialog { Filter = AppLocalization.Current.Get("player.settings.susiePluginFilter"), Multiselect = true, CheckFileExists = true, Title = AppLocalization.Current.Get("player.settings.addSusiePlugin") };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string inspectingText = AppLocalization.Current.Get("player.settings.inspectingPlugin");
        _susieStatus.Text = inspectingText;
        foreach (string path in dialog.FileNames)
        {
            if (_susie.Plugins.Any(plugin => string.Equals(plugin.PluginPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                SusiePluginInspectionResult metadata = await SusiePluginInspectionApi.InspectAsync(path);
                _susie.Plugins.Add(new SusiePluginRegistration
                {
                    PluginPath = Path.GetFullPath(path),
                    IsEnabled = true,
                    InspectionMetadata = new SusiePluginInspectionMetadata
                    {
                        DisplayName = metadata.DisplayName,
                        VersionInfo = metadata.VersionInfo,
                        Extensions = metadata.Extensions,
                        FormatNames = metadata.FormatNames
                    }
                });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                _susieStatus.Text = AppLocalization.Current.Format("player.settings.pluginInspectionFailed", Path.GetFileName(path), error.Message);
            }
        }
        RefreshSusiePluginList();
        RefreshSusieExtensions();
        if (_susieStatus.Text == inspectingText) _susieStatus.Text = AppLocalization.Current.Get("player.settings.pluginAdded");
    }

    private void RemoveSelectedPlugin()
    {
        int index = _susiePlugins.SelectedIndex;
        if (index < 0 || index >= _susie.Plugins.Count) return;
        string removed = _susie.Plugins[index].PluginPath;
        _susie.Plugins.RemoveAt(index);
        foreach (string extension in _susie.DecoderByExtension.Where(pair => string.Equals(pair.Value, removed, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
            _susie.DecoderByExtension.Remove(extension);
        RefreshSusiePluginList();
        RefreshSusieExtensions();
    }

    private void MoveSelectedPlugin(int delta)
    {
        int index = _susiePlugins.SelectedIndex;
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _susie.Plugins.Count) return;
        (_susie.Plugins[index], _susie.Plugins[target]) = (_susie.Plugins[target], _susie.Plugins[index]);
        RefreshSusiePluginList();
        _susiePlugins.SelectedIndex = target;
    }

    private void RefreshSusiePluginList()
    {
        int selected = _susiePlugins.SelectedIndex;
        bool wasRefreshing = _refreshingSusieControls;
        _refreshingSusieControls = true;
        try
        {
        _susiePlugins.BeginUpdate();
        _susiePlugins.Items.Clear();
        foreach (SusiePluginRegistration plugin in _susie.Plugins)
        {
            string state = AppLocalization.Current.Get(File.Exists(plugin.PluginPath)
                ? "player.settings.pluginRecognized"
                : "player.settings.pluginMissing");
            string name = string.IsNullOrWhiteSpace(plugin.InspectionMetadata?.DisplayName) ? Path.GetFileName(plugin.PluginPath) : plugin.InspectionMetadata.DisplayName;
            _susiePlugins.Items.Add($"{(plugin.IsEnabled ? "✓" : "□")} {name} — {state} — {plugin.PluginPath}");
        }
        _susiePlugins.EndUpdate();
        if (_susiePlugins.Items.Count > 0) _susiePlugins.SelectedIndex = Math.Clamp(selected, 0, _susiePlugins.Items.Count - 1);
        UpdateListHorizontalExtent(_susiePlugins);
        UpdateSelectedPlugin();
        }
        finally { _refreshingSusieControls = wasRefreshing; }
    }

    private void UpdateSelectedPlugin()
    {
        int index = _susiePlugins.SelectedIndex;
        bool selected = index >= 0 && index < _susie.Plugins.Count;
        _susiePluginEnabled.Enabled = selected;
        bool wasRefreshing = _refreshingSusieControls;
        _refreshingSusieControls = true;
        try { _susiePluginEnabled.Checked = selected && _susie.Plugins[index].IsEnabled; }
        finally { _refreshingSusieControls = wasRefreshing; }
    }

    private void SetSelectedPluginEnabled()
    {
        if (_refreshingSusieControls) return;
        int index = _susiePlugins.SelectedIndex;
        if (index < 0 || index >= _susie.Plugins.Count) return;
        _susie.Plugins[index].IsEnabled = _susiePluginEnabled.Checked;
        int selected = index;
        RefreshSusiePluginList();
        _susiePlugins.SelectedIndex = selected;
    }

    private void RefreshSusieExtensions()
    {
        bool wasRefreshing = _refreshingSusieControls;
        _refreshingSusieControls = true;
        try
        {
        string? selected = _susieExtension.SelectedItem as string;
        var extensions = _susie.Plugins.SelectMany(plugin => plugin.InspectionMetadata?.Extensions ?? [])
            .Concat(_susie.DecoderByExtension.Keys)
            .Concat(_susie.DisabledStandardExtensions)
            .Select(SusiePluginSettings.NormalizeExtension)
            .Where(extension => extension.Length > 1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _susieExtension.Items.Clear();
        _susieExtension.Items.AddRange(extensions);
        if (extensions.Length > 0) _susieExtension.SelectedItem = extensions.FirstOrDefault(item => item == selected) ?? extensions[0];
        RefreshSusieDecoderChoices();
        }
        finally { _refreshingSusieControls = wasRefreshing; }
    }

    private void AddSusieExtension(string extension)
    {
        string normalized = SusiePluginSettings.NormalizeExtension(extension);
        if (normalized.Length <= 1) return;
        if (!_susieExtension.Items.Cast<string>().Contains(normalized, StringComparer.OrdinalIgnoreCase)) _susieExtension.Items.Add(normalized);
        _susieExtension.SelectedItem = normalized;
    }

    private void RefreshSusieDecoderChoices()
    {
        bool wasRefreshing = _refreshingSusieControls;
        _refreshingSusieControls = true;
        try
        {
        string? extension = _susieExtension.SelectedItem as string;
        _susieDecoder.Items.Clear();
        if (extension is null) return;
        _susieDecoder.Items.Add(new KeyValuePair<string, string>("standard", AppLocalization.Current.Get("player.settings.standardDecoder")));
        foreach (SusiePluginRegistration plugin in _susie.Plugins.Where(plugin => plugin.IsEnabled
                     && (plugin.InspectionMetadata?.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase) ?? true)))
            _susieDecoder.Items.Add(new KeyValuePair<string, string>(plugin.PluginPath,
                string.IsNullOrWhiteSpace(plugin.InspectionMetadata?.DisplayName) ? Path.GetFileName(plugin.PluginPath) : plugin.InspectionMetadata.DisplayName));
        string selected = _susie.DecoderByExtension.TryGetValue(extension, out string? value) ? value : "standard";
        for (int index = 0; index < _susieDecoder.Items.Count; index++)
            if (_susieDecoder.Items[index] is KeyValuePair<string, string> item && item.Key == selected) _susieDecoder.SelectedIndex = index;
        if (_susieDecoder.SelectedIndex < 0) _susieDecoder.SelectedIndex = 0;
        int widestDecoder = _susieDecoder.Items.Cast<KeyValuePair<string, string>>()
            .Select(item => TextRenderer.MeasureText(item.Value, _susieDecoder.Font).Width + 28)
            .DefaultIfEmpty(_susieDecoder.Width)
            .Max();
        int screenLimit = Math.Max(_susieDecoder.Width, Screen.FromControl(this).WorkingArea.Width - 48);
        _susieDecoder.DropDownWidth = Math.Min(Math.Max(_susieDecoder.Width, widestDecoder), screenLimit);
        if (_susieDecoder.SelectedItem is KeyValuePair<string, string> selectedDecoder)
            _pathToolTip.SetToolTip(_susieDecoder,
                selectedDecoder.Key == "standard" ? selectedDecoder.Value : $"{selectedDecoder.Value}\n{selectedDecoder.Key}");
        _disableStandardDecoder.Checked = _susie.DisabledStandardExtensions.Contains(extension);
        _susieDecoder.Enabled = true;
        _disableStandardDecoder.Enabled = true;
        }
        finally { _refreshingSusieControls = wasRefreshing; }
    }

    private void SaveSusieDecoderChoice()
    {
        if (_refreshingSusieControls) return;
        string? extension = _susieExtension.SelectedItem as string;
        if (extension is null) return;
        if (_susieDecoder.SelectedItem is KeyValuePair<string, string> decoder)
            _susie.DecoderByExtension[extension] = decoder.Key;
        if (_disableStandardDecoder.Checked) _susie.DisabledStandardExtensions.Add(extension);
        else _susie.DisabledStandardExtensions.Remove(extension);
    }

    private void ShowSelectedPage()
    {
        if (_categories.SelectedItem is not string selectedLabel
            || !_categoryKeysByLabel.TryGetValue(selectedLabel, out string? selectedKey)
            || (_hostedEditor && _embeddedEditor && !_embeddedViewShown)) return;
        if (!_pages.TryGetValue(selectedKey, out Control? page))
        {
            page = CreateSettingsPage(selectedKey);
            if (page == null) return;
            _pages.Add(selectedKey, page);
        }
        if (_pageHost.Controls.Count == 1 && ReferenceEquals(_pageHost.Controls[0], page)) return;
        _attachingSettingsPage = true;
        try
        {
            _pageHost.SuspendLayout();
            try
            {
                foreach (Control existing in _pageHost.Controls)
                {
                    existing.SizeChanged -= HandleSettingsPageSizeChanged;
                    existing.DpiChangedAfterParent -= HandleSettingsPageDpiChangedAfterParent;
                }
                _pageHost.Controls.Clear();
                page.Dock = DockStyle.Fill;
                _pageHost.Controls.Add(page);
                page.SizeChanged -= HandleSettingsPageSizeChanged;
                page.SizeChanged += HandleSettingsPageSizeChanged;
                page.DpiChangedAfterParent -= HandleSettingsPageDpiChangedAfterParent;
                page.DpiChangedAfterParent += HandleSettingsPageDpiChangedAfterParent;
            }
            finally
            {
                _pageHost.ResumeLayout(true);
            }
        }
        finally
        {
            _attachingSettingsPage = false;
        }
        ResizeSettingsPage(page);
    }

    private Control? CreateSettingsPage(string selectedKey)
        => selectedKey switch
        {
            "player" => BuildPlayerPage(),
            "video" when _hostedEditor => BuildHostedVideoPage(),
            "input" => BuildInputPage(),
            "audio" => BuildAudioPage(),
            "MIDI" => BuildMidiPage(),
            "Playlist" => BuildPlaylistPage(),
            "image-video" when !_hostedEditor => BuildImageVideoPage(),
            "Susie" when !_hostedEditor => BuildSusiePage(),
            _ => null
        };

    private void HandleSettingsPageSizeChanged(object? sender, EventArgs e)
    {
        if (_attachingSettingsPage) return;
        if (sender is Control page) ResizeSettingsPage(page);
    }

    private void HandleSettingsPageDpiChangedAfterParent(object? sender, EventArgs e)
    {
        if (_attachingSettingsPage || sender is not Control page) return;
        if (ReferenceEquals(_lastResizedSettingsPage, page))
        {
            _lastResizedSettingsPage = null;
        }
        ResizeSettingsPage(page);
    }

    private void ResizeSettingsPage(Control page)
    {
        if (_resizingSettingsPage) return;
        _resizingSettingsPage = true;
        try
        {
            int workingAreaWidth = Screen.PrimaryScreen?.WorkingArea.Width ?? int.MaxValue;
            Control[] controls = EnumerateSettingsControls(page).ToArray();
            var visitedLayouts = new HashSet<(int AvailableWidth, int DeviceDpi, int WorkingAreaWidth)>();
            int maxPasses = controls.Length + 1;
            bool converged = false;

            for (int pass = 0; pass < maxPasses; pass++)
            {
                int availableWidth = Math.Max(1, page.ClientSize.Width - page.Padding.Horizontal);
                int dpi = page.DeviceDpi;
                var layout = (availableWidth, dpi, workingAreaWidth);
                if (ReferenceEquals(_lastResizedSettingsPage, page)
                    && _lastResizedAvailableWidth == availableWidth
                    && _lastResizedDeviceDpi == dpi
                    && _lastResizedWorkingAreaWidth == workingAreaWidth
                    && SettingsPageGeometryMatches(page, availableWidth, workingAreaWidth))
                {
                    converged = true;
                    break;
                }
                if (!visitedLayouts.Add(layout)) break;

                ApplySettingsPageGeometry(page, availableWidth, workingAreaWidth);

                int finalAvailableWidth = Math.Max(1, page.ClientSize.Width - page.Padding.Horizontal);
                int finalDpi = page.DeviceDpi;
                if (finalAvailableWidth == availableWidth
                    && finalDpi == dpi
                    && SettingsPageGeometryMatches(page, finalAvailableWidth, workingAreaWidth))
                {
                    CacheSettingsPageGeometry(page, finalAvailableWidth, finalDpi, workingAreaWidth);
                    converged = true;
                    break;
                }
            }

            if (!converged)
            {
                // Fall back to the established one-pass geometry if the page keeps changing width.
                int finalAvailableWidth = Math.Max(1, page.ClientSize.Width - page.Padding.Horizontal);
                int finalDpi = page.DeviceDpi;
                ApplySettingsPageGeometry(page, finalAvailableWidth, workingAreaWidth);
                if (SettingsPageGeometryMatches(page, finalAvailableWidth, workingAreaWidth))
                {
                    CacheSettingsPageGeometry(page, finalAvailableWidth, finalDpi, workingAreaWidth);
                }
                else
                {
                    _lastResizedSettingsPage = null;
                }
            }
        }
        finally
        {
            _resizingSettingsPage = false;
        }
    }

    private static void ApplySettingsPageGeometry(Control page, int availableWidth, int workingAreaWidth)
    {
        _ = SetWrappingLabelWidths(page, availableWidth, workingAreaWidth, applyChanges: true);
    }

    private static bool SettingsPageGeometryMatches(Control page, int availableWidth, int workingAreaWidth)
        => SetWrappingLabelWidths(page, availableWidth, workingAreaWidth, applyChanges: false);

    private void CacheSettingsPageGeometry(Control page, int availableWidth, int deviceDpi, int workingAreaWidth)
    {
        _lastResizedSettingsPage = page;
        _lastResizedAvailableWidth = availableWidth;
        _lastResizedDeviceDpi = deviceDpi;
        _lastResizedWorkingAreaWidth = workingAreaWidth;
    }

    private static IEnumerable<Control> EnumerateSettingsControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control descendant in EnumerateSettingsControls(child)) yield return descendant;
        }
    }

    private static bool SetWrappingLabelWidths(Control root, int availableWidth, int workingAreaWidth, bool applyChanges)
    {
        bool matches = true;
        foreach (Control child in root.Controls)
        {
            if (child is Label label && label.AutoSize && label.MaximumSize.Height == 0)
            {
                var size = new Size(Math.Max(180, Math.Min(availableWidth - 24, workingAreaWidth)), 0);
                if (label.MaximumSize != size)
                {
                    matches = false;
                    if (applyChanges) label.MaximumSize = size;
                }
            }
            if (!SetWrappingLabelWidths(
                child,
                Math.Max(180, child.ClientSize.Width > 0 ? child.ClientSize.Width : availableWidth),
                workingAreaWidth,
                applyChanges))
            {
                matches = false;
            }
        }
        return matches;
    }

    private static Panel NewPage(params Control[] controls)
    {
        var page = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(8),
            Margin = Padding.Empty
        };
        page.SuspendLayout();
        for (int index = controls.Length - 1; index >= 0; index--)
        {
            Control control = controls[index];
            control.TabIndex = index;
            control.Dock = DockStyle.Top;
            page.Controls.Add(control);
        }
        page.ResumeLayout(true);
        return page;
    }

    private Control[] Group(string title, params Control[] controls)
    {
        var headingFont = new Font(Font, FontStyle.Bold);
        var heading = new Label
        {
            Text = title,
            AutoSize = true,
            Font = headingFont,
            Margin = new Padding(3, 8, 3, 2)
        };
        heading.Disposed += (_, _) => headingFont.Dispose();
        var rule = new Label
        {
            AutoSize = false,
            Height = 1,
            BackColor = SystemColors.ControlDark,
            BorderStyle = BorderStyle.None,
            TabStop = false,
            Margin = new Padding(3, 0, 3, 5)
        };
        return [heading, rule, .. controls];
    }

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 5, 3, 5) };
    private static NumericUpDown Number(decimal min, decimal max, decimal value, decimal increment)
        => new() { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Increment = increment, Width = 110 };
}
