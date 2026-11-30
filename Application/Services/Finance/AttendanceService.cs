using System.Globalization;
using Application.Services.Files;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Logging;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Finance;

/// <param name="Start"><c>HH:mm</c>.</param>
/// <param name="End"><c>HH:mm</c>; before <paramref name="Start"/> runs past midnight.</param>
public sealed record ShiftInput(string Name, string Start, string End, bool IsActive);

/// <param name="ClockIn">Local <c>HH:mm</c>; required when present.</param>
/// <param name="ClockOut">Local <c>HH:mm</c>; empty while still at work, at or before <paramref name="ClockIn"/> means the next day.</param>
public sealed record AttendanceInput(AttendanceStatus Status, string? ClockIn, string? ClockOut, string? Notes);

/// <summary>The result of changing a day of the rota: the shift they are now on, or null for a day off.</summary>
public sealed record RotaChange(RotaEntry? Entry);

/// <summary>An employee's shift on a day of the rota.</summary>
public sealed record RotaEntry(int EmployeeId, DateOnly Day, int ShiftId, string ShiftName, int StartMinute, int EndMinute);

/// <summary>One employee on one day: the shift they were on (if any), what they did, and what follows from it.</summary>
public sealed record AttendanceDayRow(
    int EmployeeId, string Name, string? Position, DateOnly Day,
    RotaEntry? Shift, AttendanceStatus? Status, string? ClockIn, string? ClockOut, bool ClockOutNextDay, string? Notes,
    int? LateMinutes, int? WorkedMinutes, int AttachmentCount = 0)
{
    /// <summary>Clocked in and not out yet.</summary>
    public bool AtWork => Status == AttendanceStatus.Present && ClockIn is not null && ClockOut is null;
}

/// <summary>A document kept with an attendance day, without its bytes.</summary>
public sealed record AttendanceAttachmentInfo(
    int Id, int EmployeeId, DateOnly Day, string FileName, string ContentType, long SizeBytes, string? Note, string? AddedBy, DateTime CreatedAtUtc);

/// <summary>One employee's month: days on the rota, what they did on them, lateness and hours worked.</summary>
/// <param name="MissingDays">Days on the rota, before today, with nothing recorded.</param>
public sealed record AttendanceMonthRow(
    int EmployeeId, string Name, string? Position, bool IsActive,
    int ScheduledDays, int PresentDays, int AbsentDays, int LeaveDays, int SickDays, int MissingDays,
    int LateDays, int LateMinutes, int WorkedMinutes, int ScheduledMinutes);

public interface IAttendanceService
{
    Task<IReadOnlyList<Shift>> ListShiftsAsync(bool includeInactive);

    Task<Shift> CreateShiftAsync(ShiftInput input);

    Task<Shift?> UpdateShiftAsync(int id, ShiftInput input);

    /// <summary>Every rota entry from <paramref name="from"/> to <paramref name="to"/> (at most 62 days).</summary>
    Task<IReadOnlyList<RotaEntry>> RotaAsync(DateOnly from, DateOnly to);

    /// <summary>Puts the employee on a shift that day, or (<paramref name="shiftId"/> null) gives them the day off. Null for an unknown employee.</summary>
    Task<RotaChange?> SetRotaAsync(int employeeId, DateOnly day, int? shiftId);

    /// <summary>Copies the 7 days from <paramref name="fromStart"/> onto the 7 days from <paramref name="toStart"/>, filling only days with
    /// nothing set (active employees, active shifts). Returns how many days were filled.</summary>
    Task<int> CopyWeekAsync(DateOnly fromStart, DateOnly toStart);

    /// <summary>Every active employee (and anyone on the rota or recorded that day) on <paramref name="day"/>.</summary>
    Task<IReadOnlyList<AttendanceDayRow>> DayAsync(DateOnly day);

    /// <summary>The employee's days in the month <c>yyyy-MM</c> that have a shift or a record, oldest first. Null for an unknown employee.</summary>
    Task<IReadOnlyList<AttendanceDayRow>?> EmployeeMonthAsync(int employeeId, string month);

    /// <summary>Clocks the employee in now (today). Throws <see cref="EmployeeRuleException"/>; null for an unknown employee.</summary>
    Task<AttendanceDayRow?> ClockInAsync(int employeeId, int userId);

    /// <summary>Clocks the employee out now, closing today's (or a night shift's yesterday's) open day.</summary>
    Task<AttendanceDayRow?> ClockOutAsync(int employeeId, int userId);

    /// <summary>Writes (or replaces) what the employee did on a day.</summary>
    Task<AttendanceDayRow?> RecordAsync(int employeeId, DateOnly day, AttendanceInput input, int userId);

    /// <summary>Removes what was recorded for the employee that day. False when there was nothing.</summary>
    Task<bool> ClearAsync(int employeeId, DateOnly day, int userId);

    /// <summary>Every active employee (and anyone on the rota or recorded) for the month <c>yyyy-MM</c>.</summary>
    Task<IReadOnlyList<AttendanceMonthRow>> MonthAsync(string month);

    /// <summary>The documents kept with the employee's day, oldest first; null when nothing is recorded that day.</summary>
    Task<IReadOnlyList<AttendanceAttachmentInfo>?> AttachmentsAsync(int employeeId, DateOnly day);

    /// <summary>Keeps a document (picture or PDF, up to 5 MB) with the employee's recorded day. Throws <see cref="EmployeeRuleException"/>
    /// (<c>file_empty</c>, <c>file_too_big</c>, <c>file_type_not_allowed</c>, <c>too_many_files</c>); null when nothing is recorded that day.</summary>
    Task<AttendanceAttachmentInfo?> AddAttachmentAsync(int employeeId, DateOnly day, string fileName, Stream content, string? note, int userId, string? username);

    /// <summary>The document and its bytes; null when the day has no such file.</summary>
    Task<(AttendanceAttachmentInfo Info, byte[] Content)?> AttachmentAsync(int employeeId, DateOnly day, int attachmentId);

    /// <summary>Removes the document for good; false when the day has no such file.</summary>
    Task<bool> RemoveAttachmentAsync(int employeeId, DateOnly day, int attachmentId, int userId);
}

/// <summary>
/// Shifts, the rota (which employee works which shift on which day) and attendance (clock in / clock out, or absent, leave, sick). Lateness
/// is the clock-in time after the start of the day's shift on the rota; hours worked are clock-in to clock-out. Attendance moves no money:
/// absences show on the payroll so a deduction can be made there.
/// </summary>
public sealed class AttendanceService(ErpDbContext db, IAuditTrail audit) : IAttendanceService
{
    public const int MaxRotaDays = 62;
    public const int MaxFilesPerDay = 10;

    // ---------------------------------------------------------------- shifts

    public async Task<IReadOnlyList<Shift>> ListShiftsAsync(bool includeInactive)
        => await db.Shifts.AsNoTracking().Where(s => includeInactive || s.IsActive)
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.StartMinute).ThenBy(s => s.Name).ToListAsync();

    public async Task<Shift> CreateShiftAsync(ShiftInput input)
    {
        var shift = new Shift { CreatedAt = DateTime.UtcNow };
        Apply(shift, input);
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        audit.LogBusiness(AuditActions.Create, $"Shift '{shift.Name}' added", "Shift", entityId: shift.Id, entityLabel: shift.Name,
            details: new { start = ShiftTimes.Format(shift.StartMinute), end = ShiftTimes.Format(shift.EndMinute) });
        return shift;
    }

    public async Task<Shift?> UpdateShiftAsync(int id, ShiftInput input)
    {
        var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == id);
        if (shift is null) return null;
        Apply(shift, input);
        shift.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        audit.LogBusiness(AuditActions.Update, $"Shift '{shift.Name}' changed", "Shift", entityId: shift.Id, entityLabel: shift.Name,
            details: new { start = ShiftTimes.Format(shift.StartMinute), end = ShiftTimes.Format(shift.EndMinute), shift.IsActive });
        return shift;
    }

    private static void Apply(Shift shift, ShiftInput input)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length == 0) throw new EmployeeRuleException("name_required", "Enter the shift's name.");
        if (!ShiftTimes.TryParse(input.Start, out var start) || !ShiftTimes.TryParse(input.End, out var end))
            throw new EmployeeRuleException("bad_time", "Enter the times as HH:mm.");
        if (start == end) throw new EmployeeRuleException("bad_shift_times", "The shift must end at another time than it starts.");
        shift.Name = name[..Math.Min(name.Length, 50)];
        shift.StartMinute = start;
        shift.EndMinute = end;
        shift.IsActive = input.IsActive;
    }

    // ---------------------------------------------------------------- rota

    public async Task<IReadOnlyList<RotaEntry>> RotaAsync(DateOnly from, DateOnly to)
    {
        CheckRange(from, to);
        var (start, end) = (At(from), At(to));
        var rows = await db.ShiftAssignments.AsNoTracking().Include(a => a.Shift)
            .Where(a => a.Day >= start && a.Day <= end).OrderBy(a => a.Day).ToListAsync();
        return rows.Select(ToEntry).ToList();
    }

    public async Task<RotaChange?> SetRotaAsync(int employeeId, DateOnly day, int? shiftId)
    {
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null) return null;
        var at = At(day);
        var existing = await db.ShiftAssignments.Include(a => a.Shift).FirstOrDefaultAsync(a => a.EmployeeId == employeeId && a.Day == at);

        if (shiftId is null)
        {
            if (existing is not null)
            {
                db.ShiftAssignments.Remove(existing);
                await db.SaveChangesAsync();
            }
            return new RotaChange(null);
        }

        if (!employee.IsActive) throw new EmployeeRuleException("employee_left", "This employee has left: they cannot be put on a shift.");
        if (existing?.ShiftId == shiftId) return new RotaChange(ToEntry(existing));
        var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == shiftId);
        if (shift is null || !shift.IsActive) throw new EmployeeRuleException("unknown_shift", "Pick one of the shifts in use.");

        var assignment = existing ?? new ShiftAssignment { EmployeeId = employeeId, Day = at, CreatedAt = DateTime.UtcNow };
        assignment.ShiftId = shift.Id;
        assignment.Shift = shift;
        assignment.StartMinute = shift.StartMinute;
        assignment.EndMinute = shift.EndMinute;
        if (existing is null) db.ShiftAssignments.Add(assignment);
        else assignment.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new RotaChange(ToEntry(assignment));
    }

    public async Task<int> CopyWeekAsync(DateOnly fromStart, DateOnly toStart)
    {
        if (fromStart == toStart) throw new EmployeeRuleException("same_week", "Pick another week to copy from.");
        var (sourceStart, sourceEnd) = (At(fromStart), At(fromStart.AddDays(6)));
        var (targetStart, targetEnd) = (At(toStart), At(toStart.AddDays(6)));
        var offset = toStart.DayNumber - fromStart.DayNumber;

        var source = await db.ShiftAssignments.AsNoTracking()
            .Where(a => a.Day >= sourceStart && a.Day <= sourceEnd && a.Employee.IsActive && a.Shift.IsActive).ToListAsync();
        var taken = (await db.ShiftAssignments.AsNoTracking().Where(a => a.Day >= targetStart && a.Day <= targetEnd)
            .Select(a => new { a.EmployeeId, a.Day }).ToListAsync()).Select(a => (a.EmployeeId, a.Day.Date)).ToHashSet();

        var added = 0;
        foreach (var a in source)
        {
            var day = a.Day.Date.AddDays(offset);
            if (!taken.Add((a.EmployeeId, day))) continue;
            db.ShiftAssignments.Add(new ShiftAssignment
            {
                EmployeeId = a.EmployeeId, Day = day, ShiftId = a.ShiftId, StartMinute = a.StartMinute, EndMinute = a.EndMinute, CreatedAt = DateTime.UtcNow,
            });
            added++;
        }
        await db.SaveChangesAsync();
        if (added > 0)
            audit.LogBusiness(AuditActions.BulkInsert, $"Rota of {fromStart:yyyy-MM-dd} copied to {toStart:yyyy-MM-dd} ({added} days)", "ShiftAssignment",
                details: new { from = fromStart.ToString("yyyy-MM-dd"), to = toStart.ToString("yyyy-MM-dd"), added });
        return added;
    }

    // ---------------------------------------------------------------- attendance

    public async Task<IReadOnlyList<AttendanceDayRow>> DayAsync(DateOnly day)
    {
        var at = At(day);
        var shifts = await db.ShiftAssignments.AsNoTracking().Include(a => a.Shift).Where(a => a.Day == at).ToListAsync();
        var records = await db.AttendanceRecords.AsNoTracking().Where(r => r.Day == at).ToListAsync();
        var files = await FileCountsAsync(records.Select(r => r.Id));
        var ids = shifts.Select(s => s.EmployeeId).Concat(records.Select(r => r.EmployeeId)).ToHashSet();
        var employees = await db.Employees.AsNoTracking().Where(e => e.IsActive || ids.Contains(e.Id))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ToListAsync();

        return employees.Select(e => Row(e, day,
            shifts.FirstOrDefault(s => s.EmployeeId == e.Id), records.FirstOrDefault(r => r.EmployeeId == e.Id), files)).ToList();
    }

    public async Task<IReadOnlyList<AttendanceDayRow>?> EmployeeMonthAsync(int employeeId, string month)
    {
        var (first, last) = MonthRange(month);
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null) return null;
        var (start, end) = (At(first), At(last));
        var shifts = await db.ShiftAssignments.AsNoTracking().Include(a => a.Shift)
            .Where(a => a.EmployeeId == employeeId && a.Day >= start && a.Day <= end).ToListAsync();
        var records = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.Day >= start && r.Day <= end).ToListAsync();
        var files = await FileCountsAsync(records.Select(r => r.Id));

        return shifts.Select(s => s.Day.Date).Concat(records.Select(r => r.Day.Date)).Distinct().Order()
            .Select(d => Row(employee, DateOnly.FromDateTime(d),
                shifts.FirstOrDefault(s => s.Day.Date == d), records.FirstOrDefault(r => r.Day.Date == d), files))
            .ToList();
    }

    public async Task<AttendanceDayRow?> ClockInAsync(int employeeId, int userId)
    {
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null) return null;
        if (!employee.IsActive) throw new EmployeeRuleException("employee_left", "This employee has left.");

        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        if (await OpenRecordAsync(employeeId, today) is { } open && open.Day.Date != now.Date)
            throw new EmployeeRuleException("still_clocked_in", "They are still clocked in from yesterday: clock them out first.");

        var at = At(today);
        var record = await db.AttendanceRecords.FirstOrDefaultAsync(r => r.EmployeeId == employeeId && r.Day == at);
        if (record is { Status: AttendanceStatus.Present, ClockIn: not null })
            throw new EmployeeRuleException("already_clocked_in", "They have already clocked in today.");

        record ??= db.AttendanceRecords.Add(new AttendanceRecord { EmployeeId = employeeId, Day = at, CreatedAt = DateTime.UtcNow }).Entity;
        record.Status = AttendanceStatus.Present;
        record.ClockIn = DateTime.UtcNow;
        record.ClockOut = null;
        record.UserId = userId;
        record.UpdatedAt = record.Id == 0 ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();
        audit.LogBusiness(AuditActions.Create, $"{employee.FullName} clocked in", "AttendanceRecord", entityId: record.Id, entityLabel: employee.FullName,
            details: new { employeeId, day = today.ToString("yyyy-MM-dd") });
        return await RowAsync(employeeId, today);
    }

    public async Task<AttendanceDayRow?> ClockOutAsync(int employeeId, int userId)
    {
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null) return null;
        var record = await OpenRecordAsync(employeeId, DateOnly.FromDateTime(DateTime.Now))
            ?? throw new EmployeeRuleException("not_clocked_in", "They are not clocked in.");
        record.ClockOut = DateTime.UtcNow;
        record.UserId = userId;
        record.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var day = DateOnly.FromDateTime(record.Day);
        audit.LogBusiness(AuditActions.Update, $"{employee.FullName} clocked out", "AttendanceRecord", entityId: record.Id, entityLabel: employee.FullName,
            details: new { employeeId, day = day.ToString("yyyy-MM-dd") });
        return await RowAsync(employeeId, day);
    }

    public async Task<AttendanceDayRow?> RecordAsync(int employeeId, DateOnly day, AttendanceInput input, int userId)
    {
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null) return null;
        var now = DateTime.Now;
        if (day > DateOnly.FromDateTime(now)) throw new EmployeeRuleException("future_date", "The date cannot be in the future.");
        if (!Enum.IsDefined(input.Status)) throw new EmployeeRuleException("bad_status", "Pick present, absent, leave or sick.");

        DateTime? clockIn = null, clockOut = null;
        if (input.Status == AttendanceStatus.Present)
        {
            if (!ShiftTimes.TryParse(input.ClockIn, out var inMinute))
                throw new EmployeeRuleException("clock_in_required", "Enter the time they came in (HH:mm).");
            var localIn = day.ToDateTime(TimeOnly.MinValue).AddMinutes(inMinute);
            if (localIn > now) throw new EmployeeRuleException("future_time", "The time they came in cannot be in the future.");
            clockIn = localIn.LocalToUtc();

            if (!string.IsNullOrWhiteSpace(input.ClockOut))
            {
                if (!ShiftTimes.TryParse(input.ClockOut, out var outMinute))
                    throw new EmployeeRuleException("bad_time", "Enter the time they left as HH:mm.");
                // At or before the time in: they left the next day (a night shift).
                var localOut = day.ToDateTime(TimeOnly.MinValue).AddMinutes(outMinute <= inMinute ? outMinute + ShiftTimes.Day : outMinute);
                if (localOut > now) throw new EmployeeRuleException("future_time", "The time they left cannot be in the future.");
                clockOut = localOut.LocalToUtc();
            }
        }

        var at = At(day);
        var record = await db.AttendanceRecords.FirstOrDefaultAsync(r => r.EmployeeId == employeeId && r.Day == at);
        var isNew = record is null;
        record ??= db.AttendanceRecords.Add(new AttendanceRecord { EmployeeId = employeeId, Day = at, CreatedAt = DateTime.UtcNow }).Entity;
        record.Status = input.Status;
        record.ClockIn = clockIn;
        record.ClockOut = clockOut;
        record.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim()[..Math.Min(input.Notes.Trim().Length, 500)];
        record.UserId = userId;
        if (!isNew) record.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        audit.LogBusiness(isNew ? AuditActions.Create : AuditActions.Update, $"{employee.FullName} {input.Status} on {day:yyyy-MM-dd}", "AttendanceRecord",
            entityId: record.Id, entityLabel: employee.FullName,
            details: new { employeeId, day = day.ToString("yyyy-MM-dd"), status = input.Status.ToString(), input.ClockIn, input.ClockOut });
        return await RowAsync(employeeId, day);
    }

    public async Task<bool> ClearAsync(int employeeId, DateOnly day, int userId)
    {
        var at = At(day);
        var record = await db.AttendanceRecords.FirstOrDefaultAsync(r => r.EmployeeId == employeeId && r.Day == at);
        if (record is null) return false;
        db.AttendanceRecords.Remove(record);
        await db.SaveChangesAsync();
        audit.LogBusiness(AuditActions.Delete, $"Attendance of employee {employeeId} on {day:yyyy-MM-dd} cleared", "AttendanceRecord", entityId: record.Id,
            details: new { employeeId, day = day.ToString("yyyy-MM-dd"), status = record.Status.ToString() });
        return true;
    }

    public async Task<IReadOnlyList<AttendanceMonthRow>> MonthAsync(string month)
    {
        var (first, last) = MonthRange(month);
        var (start, end) = (At(first), At(last));
        var shifts = await db.ShiftAssignments.AsNoTracking().Where(a => a.Day >= start && a.Day <= end).ToListAsync();
        var records = await db.AttendanceRecords.AsNoTracking().Where(r => r.Day >= start && r.Day <= end).ToListAsync();
        var ids = shifts.Select(s => s.EmployeeId).Concat(records.Select(r => r.EmployeeId)).ToHashSet();
        var employees = await db.Employees.AsNoTracking().Where(e => e.IsActive || ids.Contains(e.Id))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ToListAsync();
        var today = DateTime.Now.Date;

        return employees.Select(e =>
        {
            var mine = shifts.Where(s => s.EmployeeId == e.Id).ToDictionary(s => s.Day.Date);
            var done = records.Where(r => r.EmployeeId == e.Id).ToList();
            int lateDays = 0, lateMinutes = 0, worked = 0;
            foreach (var r in done.Where(r => r.Status == AttendanceStatus.Present))
            {
                var late = Late(r, mine.GetValueOrDefault(r.Day.Date));
                if (late > 0) { lateDays++; lateMinutes += late.Value; }
                worked += Worked(r) ?? 0;
            }
            int Count(AttendanceStatus s) => done.Count(r => r.Status == s);
            var recordedDays = done.Select(r => r.Day.Date).ToHashSet();
            return new AttendanceMonthRow(
                e.Id, e.FullName, e.Position, e.IsActive,
                mine.Count, Count(AttendanceStatus.Present), Count(AttendanceStatus.Absent), Count(AttendanceStatus.Leave), Count(AttendanceStatus.Sick),
                mine.Keys.Count(d => d < today && !recordedDays.Contains(d)),
                lateDays, lateMinutes, worked, mine.Values.Sum(s => ShiftTimes.Length(s.StartMinute, s.EndMinute)));
        }).ToList();
    }

    // ---------------------------------------------------------------- documents (medical report, justification)

    public async Task<IReadOnlyList<AttendanceAttachmentInfo>?> AttachmentsAsync(int employeeId, DateOnly day)
    {
        if (await RecordIdAsync(employeeId, day) is not { } recordId) return null;
        return (await db.AttendanceAttachments.AsNoTracking().Where(a => a.AttendanceRecordId == recordId)
                .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
                .Select(a => new { a.Id, a.FileName, a.ContentType, a.SizeBytes, a.Note, a.AddedBy, a.CreatedAt }).ToListAsync())
            .Select(a => new AttendanceAttachmentInfo(a.Id, employeeId, day, a.FileName, a.ContentType, a.SizeBytes, a.Note, a.AddedBy, a.CreatedAt))
            .ToList();
    }

    public async Task<AttendanceAttachmentInfo?> AddAttachmentAsync(
        int employeeId, DateOnly day, string fileName, Stream content, string? note, int userId, string? username)
    {
        if (await RecordIdAsync(employeeId, day) is not { } recordId) return null;
        if (await db.AttendanceAttachments.CountAsync(a => a.AttendanceRecordId == recordId) >= MaxFilesPerDay)
            throw new EmployeeRuleException("too_many_files", $"A day keeps at most {MaxFilesPerDay} files.");

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer);
        if (buffer.Length == 0) throw new EmployeeRuleException("file_empty", "The file is empty.");
        if (buffer.Length > KeptFiles.MaxBytes)
            throw new EmployeeRuleException("file_too_big", "The file is bigger than 5 MB. Take the photo at a lower resolution or scan to PDF.");
        var bytes = buffer.ToArray();
        var type = KeptFiles.Sniff(bytes)
            ?? throw new EmployeeRuleException("file_type_not_allowed", "Only pictures (JPEG, PNG, WebP) and PDF files can be kept.");

        var attachment = new AttendanceAttachment
        {
            AttendanceRecordId = recordId,
            FileName = KeptFiles.CleanName(fileName, type, "document"),
            ContentType = type,
            SizeBytes = bytes.Length,
            Content = bytes,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 200)],
            UserId = userId,
            AddedBy = username,
            CreatedAt = DateTime.UtcNow,
        };
        db.AttendanceAttachments.Add(attachment);
        await db.SaveChangesAsync();

        var name = await db.Employees.AsNoTracking().Where(e => e.Id == employeeId).Select(e => e.FirstName + " " + e.LastName).FirstAsync();
        audit.LogBusiness(AuditActions.Create, $"File '{attachment.FileName}' kept with the attendance of {name.Trim()} on {day:yyyy-MM-dd}",
            "AttendanceAttachment", entityId: attachment.Id, entityLabel: name.Trim(),
            details: new { employeeId, day = day.ToString("yyyy-MM-dd"), attachment.FileName, type, sizeBytes = bytes.Length });
        return new AttendanceAttachmentInfo(attachment.Id, employeeId, day, attachment.FileName, type, bytes.Length, attachment.Note, username,
            attachment.CreatedAt);
    }

    public async Task<(AttendanceAttachmentInfo Info, byte[] Content)?> AttachmentAsync(int employeeId, DateOnly day, int attachmentId)
    {
        if (await RecordIdAsync(employeeId, day) is not { } recordId) return null;
        var a = await db.AttendanceAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == attachmentId && x.AttendanceRecordId == recordId);
        return a is null
            ? null
            : (new AttendanceAttachmentInfo(a.Id, employeeId, day, a.FileName, a.ContentType, a.SizeBytes, a.Note, a.AddedBy, a.CreatedAt), a.Content);
    }

    public async Task<bool> RemoveAttachmentAsync(int employeeId, DateOnly day, int attachmentId, int userId)
    {
        if (await RecordIdAsync(employeeId, day) is not { } recordId) return false;
        var info = await db.AttendanceAttachments.AsNoTracking().Where(x => x.Id == attachmentId && x.AttendanceRecordId == recordId)
            .Select(x => new { x.FileName, x.SizeBytes }).FirstOrDefaultAsync();
        if (info is null) return false;
        await db.AttendanceAttachments.Where(x => x.Id == attachmentId).ExecuteDeleteAsync();
        audit.LogBusiness(AuditActions.Delete, $"File '{info.FileName}' removed from the attendance of employee {employeeId} on {day:yyyy-MM-dd}",
            "AttendanceAttachment", entityId: attachmentId,
            details: new { employeeId, day = day.ToString("yyyy-MM-dd"), info.FileName, info.SizeBytes, removedBy = userId });
        return true;
    }

    private async Task<int?> RecordIdAsync(int employeeId, DateOnly day)
    {
        var at = At(day);
        return await db.AttendanceRecords.AsNoTracking().Where(r => r.EmployeeId == employeeId && r.Day == at)
            .Select(r => (int?)r.Id).FirstOrDefaultAsync();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>A clocked-in, not clocked-out day of the employee: today's, or yesterday's (a night shift still running).</summary>
    private Task<AttendanceRecord?> OpenRecordAsync(int employeeId, DateOnly today)
    {
        var from = At(today.AddDays(-1));
        return db.AttendanceRecords
            .Where(r => r.EmployeeId == employeeId && r.Day >= from && r.Status == AttendanceStatus.Present && r.ClockIn != null && r.ClockOut == null)
            .OrderByDescending(r => r.Day).FirstOrDefaultAsync();
    }

    private async Task<AttendanceDayRow?> RowAsync(int employeeId, DateOnly day)
    {
        var at = At(day);
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null) return null;
        var shift = await db.ShiftAssignments.AsNoTracking().Include(a => a.Shift).FirstOrDefaultAsync(a => a.EmployeeId == employeeId && a.Day == at);
        var record = await db.AttendanceRecords.AsNoTracking().FirstOrDefaultAsync(r => r.EmployeeId == employeeId && r.Day == at);
        return Row(employee, day, shift, record, record is null ? null : await FileCountsAsync([record.Id]));
    }

    /// <summary>How many documents each of the records keeps.</summary>
    private async Task<Dictionary<int, int>> FileCountsAsync(IEnumerable<int> recordIds)
    {
        var ids = recordIds.ToList();
        if (ids.Count == 0) return [];
        return (await db.AttendanceAttachments.AsNoTracking().Where(a => ids.Contains(a.AttendanceRecordId))
                .Select(a => a.AttendanceRecordId).ToListAsync())
            .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
    }

    private static AttendanceDayRow Row(Employee e, DateOnly day, ShiftAssignment? shift, AttendanceRecord? record, Dictionary<int, int>? files = null)
    {
        var dayStart = day.ToDateTime(TimeOnly.MinValue);
        var localIn = record?.ClockIn?.UtcToLocal();
        var localOut = record?.ClockOut?.UtcToLocal();
        return new AttendanceDayRow(
            e.Id, e.FullName, e.Position, day,
            shift is null ? null : ToEntry(shift),
            record?.Status,
            localIn is { } i ? i.ToString("HH:mm", CultureInfo.InvariantCulture) : null,
            localOut is { } o ? o.ToString("HH:mm", CultureInfo.InvariantCulture) : null,
            localOut is { } next && next.Date > dayStart,
            record?.Notes,
            record is null ? null : Late(record, shift),
            record is null ? null : Worked(record),
            record is null ? 0 : files?.GetValueOrDefault(record.Id) ?? 0);
    }

    /// <summary>Minutes after the shift's start that they clocked in (0 on time); null without a shift or a clock-in.</summary>
    private static int? Late(AttendanceRecord record, ShiftAssignment? shift)
    {
        if (shift is null || record.Status != AttendanceStatus.Present || record.ClockIn is not { } clockIn) return null;
        var minutesIntoDay = (int)Math.Floor((clockIn.UtcToLocal() - record.Day.Date).TotalMinutes);
        return Math.Max(0, minutesIntoDay - shift.StartMinute);
    }

    private static int? Worked(AttendanceRecord record)
        => record.Status == AttendanceStatus.Present && record.ClockIn is { } i && record.ClockOut is { } o
            ? Math.Max(0, (int)Math.Round((o - i).TotalMinutes))
            : null;

    private static RotaEntry ToEntry(ShiftAssignment a)
        => new(a.EmployeeId, DateOnly.FromDateTime(a.Day), a.ShiftId, a.Shift?.Name ?? "", a.StartMinute, a.EndMinute);

    private static DateTime At(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    private static void CheckRange(DateOnly from, DateOnly to)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxRotaDays)
            throw new EmployeeRuleException("bad_range", $"Pick up to {MaxRotaDays} days, the first before the last.");
    }

    /// <summary>The first and last day of a <c>yyyy-MM</c> month, or a refusal.</summary>
    public static (DateOnly First, DateOnly Last) MonthRange(string? month)
    {
        if (month is null || !DateTime.TryParseExact(month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            throw new EmployeeRuleException("bad_month", "Pick the month.");
        var first = DateOnly.FromDateTime(parsed);
        return (first, first.AddMonths(1).AddDays(-1));
    }
}
