namespace UniversalDownloader.Core;

public class SpeedScheduleRule
{
    public TimeOnly PeakStart { get; set; } = new(9, 0);
    public TimeOnly PeakEnd { get; set; } = new(18, 0);
    public string PeakRate { get; set; } = "2M";
    public string? OffPeakRate { get; set; } = null;
    public bool Enabled { get; set; } = true;

    public static SpeedScheduleRule FromWindowString(string window = "09:00-18:00", string peakRate = "2M", string? offPeakRate = null, bool enabled = true)
    {
        var rule = new SpeedScheduleRule
        {
            PeakRate = string.IsNullOrWhiteSpace(peakRate) ? "2M" : peakRate.Trim(),
            OffPeakRate = string.IsNullOrWhiteSpace(offPeakRate) || offPeakRate.Trim().Equals("unlimited", StringComparison.OrdinalIgnoreCase) || offPeakRate.Trim() == "0" ? null : offPeakRate.Trim(),
            Enabled = enabled
        };

        if (!string.IsNullOrWhiteSpace(window) && window.Contains('-'))
        {
            var parts = window.Split('-', 2);
            if (TimeOnly.TryParse(parts[0].Trim(), out var s) && TimeOnly.TryParse(parts[1].Trim(), out var e))
            {
                rule.PeakStart = s;
                rule.PeakEnd = e;
            }
        }
        return rule;
    }

    public bool IsPeak(TimeOnly time)
    {
        if (PeakStart <= PeakEnd)
        {
            return time >= PeakStart && time < PeakEnd;
        }
        else
        {
            return time >= PeakStart || time < PeakEnd;
        }
    }

    public string? GetEffectiveRate(TimeOnly? time = null)
    {
        if (!Enabled) return null;
        var t = time ?? TimeOnly.FromDateTime(DateTime.Now);
        return IsPeak(t) ? PeakRate : OffPeakRate;
    }
}
