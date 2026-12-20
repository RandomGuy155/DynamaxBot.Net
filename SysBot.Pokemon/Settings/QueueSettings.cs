using System.ComponentModel;

namespace SysBot.Pokemon;

public enum QueueOpening
{
    Manual,
    Threshold,
    Interval,
}

public class QueueSettings
{
    public override string ToString() => "Queue Settings";

    [Category("FeatureToggle"), Description("Whether users are currently allowed to join the raid request queue.")]
    public bool CanQueue { get; set; } = true;

    [Category("Toggle"), Description("How the queue opens and closes: Manual (sudo commands only), Threshold (auto-close/reopen by queue size), or Interval (timed open/close cycles).")]
    public QueueOpening QueueToggleMode { get; set; } = QueueOpening.Manual;

    [Category("Toggle"), Description("Threshold mode: close the queue automatically when queued requests reach this count.")]
    public int ThresholdLock { get; set; } = 30;

    [Category("Toggle"), Description("Threshold mode: reopen the queue automatically when queued requests drop to or below this count.")]
    public int ThresholdUnlock { get; set; } = 5;

    [Category("Toggle"), Description("Interval mode: keep the queue open for this many seconds before closing.")]
    public int IntervalOpenFor { get; set; } = 180;

    [Category("Toggle"), Description("Interval mode: keep the queue closed for this many seconds before reopening.")]
    public int IntervalCloseFor { get; set; } = 900;

    [Category("Limits"), Description("Maximum number of requests allowed in the queue. Set to 0 or less for unlimited.")]
    public int MaxQueueCount { get; set; } = 999;

    [Category("Limits"), Description("Cooldown in seconds before a user can queue another raid after their last raid starts. Set to 0 or less to disable.")]
    public int UserCooldownSeconds { get; set; } = 0;

    [Category("Limits"), Description("Allow sudo/owner users to bypass queue closed, full, duplicate, and cooldown limits.")]
    public bool BypassQueueLimitsForSudo { get; set; } = true;
}

