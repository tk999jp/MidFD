namespace MidFD;

using System.Diagnostics;

static class Program
{
    internal const string LanguageRestartActivationEnvironmentVariable = "MIDFD_LANGUAGE_RESTART_ACTIVATE";

    internal readonly record struct RestartProcessLaunchResult(bool Started, int? ProcessId);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        bool activateAfterLanguageRestart = ConsumeLanguageRestartActivationMarker();
        // 早期に例外フックを登録
        RegisterStartupExceptionHooks();
        Configuration.StartupOptions startup = Configuration.StartupArgumentParser.Parse(args);

        if (startup.Mode == Configuration.StartupMode.StorageDiagnostics)
        {
            Configuration.Storage.StorageProfileActivation activation = Configuration.Storage.StorageProfileActivationResolver.ResolveDefault(startup);
            string? diagnosticsPath = startup.DiagnosticsFilePath;
            string writtenPath = Configuration.Storage.StorageProfileDiagnosticsService.RunToFile(activation, diagnosticsPath);
            if (!string.IsNullOrWhiteSpace(diagnosticsPath))
            {
                Console.WriteLine(writtenPath);
            }
            return;
        }

        if (startup.Mode == Configuration.StartupMode.ShellDeleteProbe)
        {
            int cancelAfter = startup.ProbeCancelAfter;
            int count = startup.ProbeCount;
            string reportPath = Helpers.ShellDeleteCapabilityProbe.Run(cancelAfter, count);
            Console.WriteLine(reportPath);
            return;
        }

        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        string restartExecutablePath = Application.ExecutablePath;
        string restartWorkingDirectory = Environment.CurrentDirectory;
        string[] restartArguments = (string[])args.Clone();
        Configuration.Storage.StorageProfileActivationContext.Initialize(startup);
        ApplicationConfiguration.Initialize();
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        try
        {
            Configuration.AppSettings startupSettings = Configuration.SettingsManager.Load(
                out Configuration.SettingsManager.SettingsLoadMetadata settingsLoadMetadata);
            Services.UiText.Initialize(startupSettings.UiLanguage);

            Configuration.AuthorToolsStartupResult authorToolsStartup = Configuration.AuthorToolsStartup.Resolve(startup.AuthorToolsCommand);
            string? authorToolsNotification = ResolveAuthorToolsNotification(authorToolsStartup);
            if (!string.IsNullOrWhiteSpace(authorToolsNotification))
            {
                MessageBox.Show(
                    authorToolsNotification,
                    Services.UiText.Get("startup.authorTools.title"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            if (!TryResolveStartupProfileOverride(startup.ProfileValue,
                    ref startupSettings,
                    ref settingsLoadMetadata,
                    out string? startupProfileOverride))
            {
                return;
            }

            Configuration.Storage.SharedUserDataStartupMigrationService.InitializeForCurrentApplication(MainForm.MarkSlotCount);

            var mainForm = new MainForm(
                startupProfileOverride,
                authorToolsStartup.Enabled,
                integrationSeam: null,
                startup,
                preloadedSettings: startupSettings,
                preloadedSettingsMetadata: settingsLoadMetadata,
                activateAfterLanguageRestart: activateAfterLanguageRestart);
            Application.Run(mainForm);
            if (mainForm.RestartAfterNormalExitRequested)
            {
                try
                {
                    ProcessStartInfo restart = CreateRestartStartInfo(
                        restartExecutablePath,
                        restartArguments,
                        restartWorkingDirectory);
                    if (!TryStartRestartProcess(restart))
                    {
                        throw new InvalidOperationException("Process.Start did not create the restarted process.");
                    }
                }
                catch (Exception ex)
                {
                    Services.LogService.Error("[LanguageRestart] MidFD restart failed.", ex);
                    MessageBox.Show(
                        Services.UiText.Format("startup.languageRestartFailed", ex.Message),
                        Services.UiText.Get("app.name"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            string logPath = Services.StartupExceptionLogger.Write("Application.Run", ex);
            ShowStartupFailureMessage(logPath, ex);
        }
    }

    internal static ProcessStartInfo CreateRestartStartInfo(
        string executablePath,
        IEnumerable<string> originalArguments,
        string originalWorkingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(originalArguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalWorkingDirectory);

        var startInfo = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = originalWorkingDirectory
        };
        startInfo.Environment[LanguageRestartActivationEnvironmentVariable] = "1";
        foreach (string argument in originalArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        return startInfo;
    }

    internal static bool TryStartRestartProcess(
        ProcessStartInfo startInfo,
        Func<ProcessStartInfo, RestartProcessLaunchResult>? startForTest = null,
        Func<int, bool>? allowForegroundWindowForTest = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        RestartProcessLaunchResult launch;
        if (startForTest != null)
        {
            launch = startForTest(startInfo);
        }
        else
        {
            using Process? process = Process.Start(startInfo);
            launch = process == null
                ? new RestartProcessLaunchResult(false, null)
                : new RestartProcessLaunchResult(true, process.Id);
        }

        if (!launch.Started)
        {
            Services.LogService.Warn($"[LanguageRestart] Process.Start failed. parentPid={Environment.ProcessId}");
            return false;
        }

        bool allowForegroundAccepted = false;
        bool allowForegroundAttempted = false;
        if (launch.ProcessId is int childProcessId)
        {
            allowForegroundAttempted = true;
            try
            {
                allowForegroundAccepted = allowForegroundWindowForTest?.Invoke(childProcessId)
                    ?? AllowSetForegroundWindow(childProcessId);
            }
            catch (Exception ex)
            {
                Services.LogService.Warn($"[LanguageRestart] AllowSetForegroundWindow failed. childPid={childProcessId} error={ex.Message}");
            }
        }

        Services.LogService.Info(
            $"[LanguageRestart] Process.Start succeeded. parentPid={Environment.ProcessId} childPid={launch.ProcessId?.ToString() ?? "unknown"} " +
            $"allowSetForegroundWindowAttempted={allowForegroundAttempted} allowSetForegroundWindowAccepted={allowForegroundAccepted}");
        return true;
    }

    internal static bool ConsumeLanguageRestartActivationMarker()
        => ConsumeLanguageRestartActivationMarker(
            () => Environment.GetEnvironmentVariable(LanguageRestartActivationEnvironmentVariable),
            () => Environment.SetEnvironmentVariable(LanguageRestartActivationEnvironmentVariable, null));

    internal static bool ConsumeLanguageRestartActivationMarker(Func<string?> readValue, Action clearValue)
    {
        ArgumentNullException.ThrowIfNull(readValue);
        ArgumentNullException.ThrowIfNull(clearValue);
        string? value = readValue();
        clearValue();
        return string.Equals(value, "1", StringComparison.Ordinal);
    }

    private static string? ResolveAuthorToolsNotification(Configuration.AuthorToolsStartupResult result)
    {
        if (result.HasConflict)
        {
            return Services.UiText.Get("startup.authorTools.conflict");
        }

        if (result.SaveFailed)
        {
            string previousState = Services.UiText.Get(result.Enabled
                ? "startup.authorTools.enabled"
                : "startup.authorTools.disabled");
            return Services.UiText.Format(
                "startup.authorTools.saveFailed",
                previousState,
                ExtractAuthorToolsNotificationDetail(result.Notification));
        }

        if (!string.IsNullOrWhiteSpace(result.Notification))
        {
            return Services.UiText.Format(
                "startup.authorTools.loadFailed",
                ExtractAuthorToolsNotificationDetail(result.Notification));
        }

        return null;
    }

    private static string ExtractAuthorToolsNotificationDetail(string? notification)
    {
        if (string.IsNullOrWhiteSpace(notification))
        {
            return string.Empty;
        }

        int separator = notification.LastIndexOf(": ", StringComparison.Ordinal);
        return separator < 0 ? notification : notification[(separator + 2)..];
    }

    private static void RegisterStartupExceptionHooks()
    {
        // WinForms UI スレッド例外
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (sender, e) =>
        {
            Services.StartupExceptionLogger.Write("Application.ThreadException", e.Exception);
            try
            {
                MessageBox.Show(
                    Services.UiText.Get("startup.uiThreadException"),
                    Services.UiText.Get("app.name"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch { }
        };

        // 一般的な未処理例外
        AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
        {
            Services.StartupExceptionLogger.Write("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        };

        // 非同期 Task 内の未処理例外
        TaskScheduler.UnobservedTaskException += (sender, e) =>
        {
            Services.StartupExceptionLogger.Write("TaskScheduler.UnobservedTaskException", e.Exception);
            // ログに記録するのみとし、SetObserved() は行わない (既定の挙動を尊重)
        };
    }

    private static void ShowStartupFailureMessage(string logPath, Exception ex)
    {
        try
        {
            string message = Services.UiText.Format(
                "startup.failure.message",
                string.IsNullOrEmpty(logPath) ? Services.UiText.Get("startup.logNotSaved") : logPath,
                ex.GetType().Name,
                ex.Message);

            MessageBox.Show(
                message,
                Services.UiText.Get("startup.failure.title"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch
        {
            // MessageBox 自体が失敗した場合はどうしようもないので無視
        }
    }


    private static bool TryResolveStartupProfileOverride(
        string? profileArgument,
        ref Configuration.AppSettings settings,
        ref Configuration.SettingsManager.SettingsLoadMetadata settingsLoadMetadata,
        out string? startupProfileOverride)
    {
        startupProfileOverride = profileArgument;
        Configuration.AppSettings settingsBeforeProfileSelection = settings.Clone();

        if (Services.FeatureProfileService.TryResolveProfile(startupProfileOverride, out Models.FeatureProfile startupProfile))
        {
            startupProfileOverride = Services.FeatureProfileService.ToSettingValue(startupProfile);
            return true;
        }

        if (settingsLoadMetadata.IsProfileExplicit && Services.FeatureProfileService.TryResolveProfile(settings.Profile, out _))
        {
            startupProfileOverride = null;
            return true;
        }

        if (!ShouldShowFeatureProfileSelection(settingsLoadMetadata))
        {
            startupProfileOverride = null;
            return true;
        }

        try
        {
            settings.Input ??= new Configuration.InputSettings();
            settings.FileOperations ??= new Configuration.FileOperationsSettings();
            settings.Appearance ??= new Configuration.AppearanceSettings();
            settings.BrowserTabs ??= new Configuration.BrowserTabSettings();
            using var dialog = new Dialogs.FeatureProfileSelectionDialog(settings, isFirstLaunch: true);
            var result = dialog.ShowDialog();
            if (result != DialogResult.OK)
            {
                return false;
            }

            Services.FeatureProfileService.ApplyRuntimeProfile(settings, dialog.SelectedProfile, settingsLoadMetadata.IsMouseGesturesExplicit);
            settings.WorkspaceSnapshotEnabledOverride = dialog.WorkspaceSnapshotEnabledOverride;
            settings.Input ??= new Configuration.InputSettings();
            settings.FileOperations ??= new Configuration.FileOperationsSettings();
            settings.Preview ??= new Configuration.PreviewSettings();
            settings.SevenZip ??= new Configuration.SevenZipSettings();
            settings.ExternalTools ??= new Configuration.ExternalToolsSettings();
            settings.Input.FunctionKeyProfile = dialog.UseFdCompatibleFunctionKeys
                ? Configuration.InputSettings.FdCompatibleProfileValue
                : Configuration.InputSettings.StandardProfileValue;
            settings.Input.EnableShiftIncrementalSearch = dialog.EnableShiftIncrementalSearch;
            settings.Input.EnableMouseGestures = dialog.EnableMouseGestures;
            settings.Input.ShowFunctionBarTooltips = dialog.ShowFunctionBarTooltips;
            settings.FileOperations.EnableDragArchiveHandoff = dialog.EnableDragArchiveHandoff;
            settings.FileOperations.IncludeDragZipManifest = dialog.IncludeDragZipManifest;
            settings.FileOperations.UseMidFdManagedTrash = dialog.UseMidFdManagedTrash;
            settings.FileOperations.ClipboardPasteTextAsFileEnabled = dialog.ClipboardPasteTextAsFileEnabled;
            settings.Appearance.ShowPathAsBreadcrumb = dialog.ShowPathAsBreadcrumb;
            settings.Appearance.ShowBrowserToolbar = dialog.ShowBrowserToolbar;
            settings.Appearance.ShowFunctionBar = dialog.ShowFunctionBar;
            settings.Appearance.FileDisplayMode = dialog.FileDisplayMode;
            if (dialog.IsAutoColorSelection)
            {
                settings.Appearance.ColorSelectionMode = Configuration.AppearanceSettings.AutoColorSelectionMode;
                settings.Appearance.ExplicitColorPresetKey = null;
                settings.Appearance.ColorTheme = Services.FileListColorResolver.ResolveInputProfileDefaultPresetKey(settings.Input.FunctionKeyProfile);
            }
            else
            {
                string canonicalPresetKey = Services.FileListColorResolver.CanonicalizePresetKey(dialog.ColorTheme);
                settings.Appearance.ColorSelectionMode = Configuration.AppearanceSettings.ExplicitColorSelectionMode;
                settings.Appearance.ExplicitColorPresetKey = canonicalPresetKey;
                settings.Appearance.ColorTheme = canonicalPresetKey;
            }
            settings.UiLanguage = dialog.UiLanguage;
            settings.BrowserTabs.LayoutMode = dialog.LayoutMode;
            settings.SevenZip.ExePath = NormalizeOptionalPath(dialog.SevenZipPath);
            settings.ExternalTools.ExternalEditorPath = NormalizeOptionalPath(dialog.ExternalEditorPath);
            settings.ExternalTools.ExternalEditorSearchHitArgumentTemplate = NormalizeOptionalPath(dialog.ExternalEditorSearchHitArgumentTemplate);
            ApplyStartupRestorePreset(settings.Session, dialog.RestoreStartupState);
            Runtime.CommandApplicationResult saveResult = DispatchInitialSettingsSave(settings, new Runtime.SettingsApplicationCoordinator());
            InitialSettingsSaveEvaluation saveEvaluation = EvaluateInitialSettingsSave(saveResult);
            if (saveEvaluation.Outcome == InitialSettingsSaveOutcome.CommandNotAccepted)
            {
                return false;
            }

            if (saveEvaluation.Outcome == InitialSettingsSaveOutcome.PrimarySaveFailed)
            {
                MessageBox.Show(
                    saveEvaluation.UserMessage,
                    Services.UiText.Get("startup.settingsSaveError.title"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            else if (saveEvaluation.Outcome == InitialSettingsSaveOutcome.PrimarySavedBackupFailed)
            {
                MessageBox.Show(
                    saveEvaluation.UserMessage,
                    Services.UiText.Get("startup.settingsBackupWarning.title"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            if (saveEvaluation.Outcome is InitialSettingsSaveOutcome.Saved or InitialSettingsSaveOutcome.PrimarySavedBackupFailed)
            {
                settingsLoadMetadata = new Configuration.SettingsManager.SettingsLoadMetadata
                {
                    IsProfileExplicit = true,
                    IsMouseGesturesExplicit = true,
                    LoadKind = Configuration.SettingsManager.SettingsLoadKind.NormalPrimary
                };
            }
            else if (saveEvaluation.Outcome == InitialSettingsSaveOutcome.PrimarySaveFailed)
            {
                settings = settingsBeforeProfileSelection;
            }
            if (saveEvaluation.Outcome is InitialSettingsSaveOutcome.Saved or InitialSettingsSaveOutcome.PrimarySavedBackupFailed)
            {
                Services.UiText.Initialize(settings.UiLanguage);
            }

            startupProfileOverride = Services.FeatureProfileService.ToSettingValue(dialog.SelectedProfile);
            return true;
        }
        catch (Exception ex)
        {
            Services.StartupExceptionLogger.Write("FeatureProfileSelection", ex);
            return false;
        }
    }

    internal static bool ShouldShowFeatureProfileSelection(Configuration.SettingsManager.SettingsLoadMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return metadata.LoadKind == Configuration.SettingsManager.SettingsLoadKind.TrueFirstLaunch;
    }

    internal static Runtime.CommandApplicationResult DispatchInitialSettingsSave(
        Configuration.AppSettings settings,
        Runtime.ISettingsApplicationPort settingsApplication)
    {
        var application = new Runtime.BootstrapSettingsCommandApplicationCoordinator(settingsApplication);
        var dispatcher = new Commands.CommandDispatcher(new Commands.CommandRegistry(), application);
        return dispatcher.Dispatch(
            Commands.CommandIds.AppSettingsSave,
            new Commands.CommandExecutionContext
            {
                Scope = Commands.CommandScope.Global,
                Source = "Program.FirstLaunchProfileSelection",
                SettingsSave = new Commands.SettingsSaveCommandContext(settings)
            });
    }

    internal static InitialSettingsSaveEvaluation EvaluateInitialSettingsSave(Runtime.CommandApplicationResult commandResult)
    {
        if (!commandResult.Handled ||
            commandResult.Effect is not { } effect ||
            effect.Kind != Runtime.CommandApplicationEffectKind.SettingsSaveCompleted ||
            effect.SettingsSaveResult is not { } saveResult)
        {
            return new InitialSettingsSaveEvaluation(InitialSettingsSaveOutcome.CommandNotAccepted, null);
        }

        if (!saveResult.PrimarySaved)
        {
            return new InitialSettingsSaveEvaluation(
                InitialSettingsSaveOutcome.PrimarySaveFailed,
                Services.UiText.Get("startup.settingsSaveFailed"));
        }

        if (!saveResult.BackupSucceeded)
        {
            return new InitialSettingsSaveEvaluation(
                InitialSettingsSaveOutcome.PrimarySavedBackupFailed,
                Services.UiText.Get("startup.settingsBackupFailed"));
        }

        return new InitialSettingsSaveEvaluation(InitialSettingsSaveOutcome.Saved, null);
    }

    internal enum InitialSettingsSaveOutcome
    {
        CommandNotAccepted,
        Saved,
        PrimarySavedBackupFailed,
        PrimarySaveFailed
    }

    internal readonly record struct InitialSettingsSaveEvaluation(
        InitialSettingsSaveOutcome Outcome,
        string? UserMessage);

    private static string? NormalizeOptionalPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private static void ApplyStartupRestorePreset(Configuration.SessionSettings session, bool enabled)
    {
        session ??= new Configuration.SessionSettings();
        session.RestoreStartupState = enabled;
        session.RestoreTabsOnStartup = enabled;
        session.RestoreLastPath = enabled;
        session.RestoreDisplayState = enabled;
        session.RestoreWindowBounds = enabled;
        session.RestoreColumnCount = enabled;
        session.RestoreSort = enabled;
    }
}
