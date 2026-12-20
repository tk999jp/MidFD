using System;
using System.Drawing;
using System.Windows.Forms;

namespace MidFD.Services;

public enum StatusKind
{
    Normal,
    Result,
    Error
}

/// <summary>
/// 通知およびステータス表示を管理するサービス。
/// MainForm の表示領域とタイマー制御をカプセル化する。
/// </summary>
public class NotificationService
{
    private readonly ToolStripStatusLabel _statusLabel;
    private readonly System.Windows.Forms.Timer _messageTimer;
    private readonly Func<StatusKind, Color> _colorResolver;
    private readonly Func<long> _tickProvider;
    private readonly int _defaultIntervalMs;
    private string? _activeTemporaryScope;
    private long? _normalDeadlineTick;
    private long? _searchDeadlineTick;
    private Action? _searchExpiredCallback;

    public event EventHandler? NormalNotificationExpired;

    /// <summary>
    /// 一時メッセージ（Show）が表示された後、自動的に戻るデフォルトのメッセージ。
    /// 初期値は "Ready."
    /// </summary>
    public string DefaultMessage { get; set; } = "Ready.";

    /// <summary>
    /// デフォルトメッセージの種別。デフォルトに戻った際の色適用に使用する。
    /// </summary>
    public StatusKind DefaultMessageKind { get; set; } = StatusKind.Normal;

    /// <summary>
    /// 現在表示中のメッセージの種別。
    /// </summary>
    public StatusKind ActiveMessageKind { get; private set; } = StatusKind.Normal;

    public bool IsTemporaryMessageActive { get; private set; }

    public NotificationService(ToolStripStatusLabel statusLabel, System.Windows.Forms.Timer messageTimer, Func<StatusKind, Color> colorResolver)
        : this(statusLabel, messageTimer, colorResolver, null)
    {
    }

    internal NotificationService(
        ToolStripStatusLabel statusLabel,
        System.Windows.Forms.Timer messageTimer,
        Func<StatusKind, Color> colorResolver,
        Func<long>? tickProvider)
    {
        _statusLabel = statusLabel ?? throw new ArgumentNullException(nameof(statusLabel));
        _messageTimer = messageTimer ?? throw new ArgumentNullException(nameof(messageTimer));
        _colorResolver = colorResolver ?? throw new ArgumentNullException(nameof(colorResolver));
        _tickProvider = tickProvider ?? (() => Environment.TickCount64);
        _defaultIntervalMs = Math.Max(1, _messageTimer.Interval);

        // タイマーのイベントをサービス側で処理する
        _messageTimer.Tick += (_, _) => HandleTimerTick();
    }

    /// <summary>
    /// 指定されたメッセージをステータスバーに表示し、一定時間後にクリアする。
    /// </summary>
    /// <param name="message">表示するメッセージ</param>
    /// <param name="kind">表示色の種別</param>
    public void Show(string message, StatusKind kind = StatusKind.Normal)
    {
        long nowTick = _tickProvider();
        _activeTemporaryScope = null;
        IsTemporaryMessageActive = true;
        ActiveMessageKind = kind;
        _statusLabel.Text = message;
        _statusLabel.ForeColor = _colorResolver(kind);
        _normalDeadlineTick = unchecked(nowTick + _defaultIntervalMs);
        UpdateTimerSchedule(nowTick);
    }

    public void ShowScopedTemporary(string scopeKey, string message, int? timeoutMs = null, StatusKind kind = StatusKind.Normal)
    {
        if (string.IsNullOrWhiteSpace(scopeKey))
        {
            throw new ArgumentException("Scope key is required.", nameof(scopeKey));
        }

        long nowTick = _tickProvider();
        _activeTemporaryScope = scopeKey;
        IsTemporaryMessageActive = true;
        ActiveMessageKind = kind;
        _statusLabel.Text = message;
        _statusLabel.ForeColor = _colorResolver(kind);
        _normalDeadlineTick = timeoutMs is > 0
            ? unchecked(nowTick + timeoutMs.Value)
            : null;
        UpdateTimerSchedule(nowTick);
    }

    public bool ClearScopedTemporary(string scopeKey)
    {
        if (!IsTemporaryMessageActive || !string.Equals(_activeTemporaryScope, scopeKey, StringComparison.Ordinal))
        {
            return false;
        }

        long nowTick = _tickProvider();
        _normalDeadlineTick = null;
        _activeTemporaryScope = null;
        IsTemporaryMessageActive = false;
        _statusLabel.Text = DefaultMessage;
        ActiveMessageKind = DefaultMessageKind;
        _statusLabel.ForeColor = _colorResolver(DefaultMessageKind);
        UpdateTimerSchedule(nowTick);
        return true;
    }

    public void SetDefaultMessage(string message, StatusKind kind = StatusKind.Normal, bool applyToVisibleMessage = false)
    {
        DefaultMessage = message;
        DefaultMessageKind = kind;
        if (!applyToVisibleMessage)
        {
            return;
        }

        long nowTick = _tickProvider();
        _normalDeadlineTick = null;
        _activeTemporaryScope = null;
        IsTemporaryMessageActive = false;
        ActiveMessageKind = kind;
        _statusLabel.Text = message;
        _statusLabel.ForeColor = _colorResolver(kind);
        UpdateTimerSchedule(nowTick);
    }

    public void ScheduleSearchDisplayExpiry(long deadlineTick, Action onExpired)
    {
        ArgumentNullException.ThrowIfNull(onExpired);

        long nowTick = _tickProvider();
        if (unchecked(nowTick - deadlineTick) >= 0)
        {
            _searchDeadlineTick = null;
            _searchExpiredCallback = null;
            onExpired();
            UpdateTimerSchedule(_tickProvider());
            return;
        }

        _searchDeadlineTick = deadlineTick;
        _searchExpiredCallback = onExpired;
        UpdateTimerSchedule(nowTick);
    }

    public void CancelSearchDisplayExpiry()
    {
        if (_searchDeadlineTick == null && _searchExpiredCallback == null)
        {
            return;
        }

        _searchDeadlineTick = null;
        _searchExpiredCallback = null;
        UpdateTimerSchedule(_tickProvider());
    }

    internal void ProcessTimerTickForTest()
    {
        HandleTimerTick();
    }

    private void HandleTimerTick()
    {
        long nowTick = _tickProvider();
        _messageTimer.Stop();

        bool normalExpired = _normalDeadlineTick is long normalDeadline &&
                             unchecked(nowTick - normalDeadline) >= 0;
        bool searchExpired = _searchDeadlineTick is long searchDeadline &&
                             unchecked(nowTick - searchDeadline) >= 0;

        if (normalExpired)
        {
            _normalDeadlineTick = null;
            _activeTemporaryScope = null;
            IsTemporaryMessageActive = false;
            _statusLabel.Text = DefaultMessage;
            ActiveMessageKind = DefaultMessageKind;
            _statusLabel.ForeColor = _colorResolver(DefaultMessageKind);
        }

        Action? searchCallback = null;
        if (searchExpired)
        {
            searchCallback = _searchExpiredCallback;
            _searchDeadlineTick = null;
            _searchExpiredCallback = null;
        }

        if (normalExpired)
        {
            NormalNotificationExpired?.Invoke(this, EventArgs.Empty);
        }

        if (searchExpired)
        {
            searchCallback?.Invoke();
        }

        UpdateTimerSchedule(_tickProvider());
    }

    private void UpdateTimerSchedule(long nowTick)
    {
        long? earliest = (_normalDeadlineTick, _searchDeadlineTick) switch
        {
            (long n, long s) => unchecked(n - s) <= 0 ? n : s,
            (long n, null) => n,
            (null, long s) => s,
            _ => null
        };

        _messageTimer.Stop();
        if (earliest is not long targetTick)
        {
            _messageTimer.Interval = _defaultIntervalMs;
            return;
        }

        long remaining = unchecked(targetTick - nowTick);
        int intervalMs = remaining <= 1
            ? 1
            : (int)Math.Min(int.MaxValue, remaining);
        _messageTimer.Interval = intervalMs;
        _messageTimer.Start();
    }

    /// <summary>
    /// ステータスバーにメッセージを表示し、自動リセットタイマーを停止する（永続表示用）。
    /// また、DefaultMessage もこのメッセージで上書きし、以降の Show() 後の復帰先とする。
    /// </summary>
    /// <param name="message">表示するメッセージ</param>
    /// <param name="kind">表示色の種別</param>
    public void SetPersistent(string message, StatusKind kind = StatusKind.Normal)
    {
        SetDefaultMessage(message, kind, applyToVisibleMessage: true);
    }

    /// <summary>
    /// 現在の配色設定変更をステータスラベルに強制再反映する。
    /// </summary>
    public void ApplyCurrentColors()
    {
        _statusLabel.ForeColor = _colorResolver(ActiveMessageKind);
    }

    /// <summary>
    /// 現在の配色設定変更をステータスラベルに強制再反映する。
    /// </summary>
    public void ApplyCurrentColors(StatusKind currentActiveKind)
    {
        ActiveMessageKind = currentActiveKind;
        _statusLabel.ForeColor = _colorResolver(currentActiveKind);
    }
}
