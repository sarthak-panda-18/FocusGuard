using System.Security;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace FocusGuard.Services;

/// <summary>
/// Tracks uninterrupted continuous screen activity and delivers gentle 20-20-20 eye rest
/// and stretch/hydration Windows toast reminders without stealing window focus.
/// </summary>
public sealed class BreakReminderService
{
    private const int RestResetGapSeconds = 20;

    private readonly AppSettings _settings;
    private int _eyeContinuousSeconds;
    private int _hydrationContinuousSeconds;
    private int _idleRestAccumulated;

    public int SecondsUntilNextEyeBreak => _settings.EyeBreakEnabled
        ? Math.Max(0, (_settings.EyeBreakIntervalMinutes * 60) - Volatile.Read(ref _eyeContinuousSeconds))
        : 0;

    public string EyeBreakStatusText
    {
        get
        {
            if (!_settings.EyeBreakEnabled) return "Eye rest off";
            var minsLeft = Math.Max(1, (int)Math.Ceiling(SecondsUntilNextEyeBreak / 60.0));
            return $"Eye break in {minsLeft}m";
        }
    }

    public BreakReminderService(AppSettings settings)
    {
        _settings = settings;
    }

    public void Tick(bool isCounting, double idleSeconds, bool isOnFocusBreak)
    {
        if (!isCounting || isOnFocusBreak || idleSeconds >= RestResetGapSeconds)
        {
            _idleRestAccumulated++;
            // Reset continuous fatigue counters after stepping away / resting >= 20s.
            if (!isCounting || _idleRestAccumulated >= RestResetGapSeconds)
            {
                Volatile.Write(ref _eyeContinuousSeconds, 0);
                _hydrationContinuousSeconds = 0;
            }
            return;
        }

        _idleRestAccumulated = 0;

        if (_settings.EyeBreakEnabled)
        {
            var nextEye = Volatile.Read(ref _eyeContinuousSeconds) + 1;
            var target = _settings.EyeBreakIntervalMinutes * 60;
            if (nextEye >= target)
            {
                Volatile.Write(ref _eyeContinuousSeconds, 0);
                ShowWellnessToast(
                    "20-20-20 Eye Break",
                    "Look 20 feet away for 20 seconds to relax your eyes.");
            }
            else
            {
                Volatile.Write(ref _eyeContinuousSeconds, nextEye);
            }
        }
        else
        {
            Volatile.Write(ref _eyeContinuousSeconds, 0);
        }

        if (_settings.HydrationBreakEnabled)
        {
            _hydrationContinuousSeconds++;
            var target = _settings.HydrationBreakIntervalMinutes * 60;
            if (_hydrationContinuousSeconds >= target)
            {
                _hydrationContinuousSeconds = 0;
                ShowWellnessToast(
                    "Hydrate & Stretch",
                    $"You've been active for {_settings.HydrationBreakIntervalMinutes} minutes — grab water and stretch your shoulders.");
            }
        }
        else
        {
            _hydrationContinuousSeconds = 0;
        }
    }

    private static void ShowWellnessToast(string title, string body)
    {
        try
        {
            var toast = new AppNotificationBuilder()
                .AddText(SecurityElement.Escape(title) ?? title)
                .AddText(SecurityElement.Escape(body) ?? body)
                .BuildNotification();
            AppNotificationManager.Default.Show(toast);
        }
        catch { }
    }
}
