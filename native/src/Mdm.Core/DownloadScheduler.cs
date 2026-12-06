namespace Mdm.Core;

/// <summary>
/// Jendela jadwal unduhan (port iOS: scheduler window). Unduhan baru hanya
/// mulai di dalam jendela; di luar jendela antrean menunggu (yang sedang
/// jalan dibiarkan selesai — sama seperti iOS yang hanya meng-gate saat app jalan).
/// Jendela boleh melewati tengah malam (mis. 22:00–06:00).
/// </summary>
public sealed class DownloadScheduler
{
    public bool Enabled { get; set; }
    /// <summary>Jam mulai jendela (waktu lokal).</summary>
    public TimeSpan Start { get; set; } = new(22, 0, 0);
    /// <summary>Jam selesai jendela (waktu lokal).</summary>
    public TimeSpan End { get; set; } = new(6, 0, 0);

    public bool IsWithinWindow(DateTime now)
    {
        if (!Enabled) return true;
        var t = now.TimeOfDay;
        if (Start <= End) return t >= Start && t < End;
        return t >= Start || t < End; // Melewati tengah malam.
    }

    public static DownloadScheduler FromSettings(MdmSettings s) => new()
    {
        Enabled = s.SchedulerEnabled,
        Start = TimeSpan.TryParse(s.SchedulerStart, out var a) ? a : new TimeSpan(22, 0, 0),
        End = TimeSpan.TryParse(s.SchedulerEnd, out var b) ? b : new TimeSpan(6, 0, 0),
    };
}
