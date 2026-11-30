using System.ComponentModel.DataAnnotations;
using Core.Entities.Base;

namespace Core.Entities.Finance;

/// <summary>
/// A shift the shop works ("Morning 08:00-16:00"). Times are minutes after local midnight; an end before the start is a shift that runs past
/// midnight ("Night 22:00-06:00").
/// </summary>
public class Shift : BaseEntity, IEntityBase<int>
{
    [StringLength(50)]
    public string Name { get; set; } = null!;

    /// <summary>Minutes after midnight (0-1439).</summary>
    public int StartMinute { get; set; }

    /// <summary>Minutes after midnight (0-1439); before <see cref="StartMinute"/> means the next day.</summary>
    public int EndMinute { get; set; }

    /// <summary>A shift no longer used: kept for the rota it is on, not offered for new days.</summary>
    public bool IsActive { get; set; } = true;

    public int LengthMinutes => ShiftTimes.Length(StartMinute, EndMinute);
}

/// <summary>
/// One employee on one shift on one day (the rota). The shift's times are copied, so changing a shift later does not rewrite past days.
/// No row for a day means a day off.
/// </summary>
public class ShiftAssignment : BaseEntity, IEntityBase<int>
{
    public int EmployeeId { get; set; }

    public Employee Employee { get; set; } = null!;

    /// <summary>The local day the shift starts (date only).</summary>
    public DateTime Day { get; set; }

    public int ShiftId { get; set; }

    public Shift Shift { get; set; } = null!;

    public int StartMinute { get; set; }

    public int EndMinute { get; set; }
}

public enum AttendanceStatus
{
    /// <summary>Came to work (clocked in).</summary>
    Present = 0,
    /// <summary>Did not come, without leave.</summary>
    Absent = 1,
    /// <summary>A day off that was agreed (holiday, leave).</summary>
    Leave = 2,
    /// <summary>Off sick.</summary>
    Sick = 3,
}

/// <summary>
/// What one employee did on one local day: present (with the times they clocked in and out), absent, on leave or sick. One row per employee
/// per day.
/// </summary>
public class AttendanceRecord : BaseEntity, IEntityBase<int>
{
    public int EmployeeId { get; set; }

    public Employee Employee { get; set; } = null!;

    /// <summary>The local day (date only); for a night shift, the day it started.</summary>
    public DateTime Day { get; set; }

    public AttendanceStatus Status { get; set; }

    /// <summary>When they started (UTC); only for <see cref="AttendanceStatus.Present"/>.</summary>
    public DateTime? ClockIn { get; set; }

    /// <summary>When they left (UTC); null while still at work.</summary>
    public DateTime? ClockOut { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }

    /// <summary>Who recorded it last.</summary>
    public int UserId { get; set; }
}

public static class ShiftTimes
{
    public const int Day = 24 * 60;

    /// <summary>How long a shift from <paramref name="start"/> to <paramref name="end"/> lasts, running past midnight when end is before start.</summary>
    public static int Length(int start, int end) => end > start ? end - start : end + Day - start;

    /// <summary><c>HH:mm</c>.</summary>
    public static string Format(int minute) => $"{minute / 60:00}:{minute % 60:00}";

    /// <summary>Reads <c>HH:mm</c> (or <c>H:mm</c>) into minutes after midnight.</summary>
    public static bool TryParse(string? text, out int minute)
    {
        minute = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m)) return false;
        if (h is < 0 or > 23 || m is < 0 or > 59 || parts[1].Length != 2) return false;
        minute = h * 60 + m;
        return true;
    }
}
