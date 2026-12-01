using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Application.Services.Finance;
using Core.Entities.Finance;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Employees;

public sealed record ShiftDto
{
    public required int Id { get; init; }

    public required string Name { get; init; }

    /// <summary><c>HH:mm</c>.</summary>
    public required string Start { get; init; }

    /// <summary><c>HH:mm</c>; before <see cref="Start"/> runs past midnight.</summary>
    public required string End { get; init; }

    public required int LengthMinutes { get; init; }

    public required bool IsActive { get; init; }
}

public sealed record ShiftRequest
{
    [Required, StringLength(50)]
    public required string Name { get; init; }

    /// <summary><c>HH:mm</c>.</summary>
    [Required, RegularExpression(@"^\d{1,2}:\d{2}$")]
    public required string Start { get; init; }

    /// <summary><c>HH:mm</c>; before <see cref="Start"/> runs past midnight.</summary>
    [Required, RegularExpression(@"^\d{1,2}:\d{2}$")]
    public required string End { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record RotaEntryDto
{
    public required int EmployeeId { get; init; }

    /// <summary><c>yyyy-MM-dd</c>.</summary>
    public required string Day { get; init; }

    public required int ShiftId { get; init; }

    public required string ShiftName { get; init; }

    /// <summary><c>HH:mm</c> (as it was when they were put on it).</summary>
    public required string Start { get; init; }

    public required string End { get; init; }
}

public sealed record RotaRequest
{
    /// <summary>The shift; null for a day off.</summary>
    public int? ShiftId { get; init; }
}

public sealed record CopyWeekRequest
{
    /// <summary>First day of the week to copy.</summary>
    public required DateOnly From { get; init; }

    /// <summary>First day of the week to fill (only days with nothing set are filled).</summary>
    public required DateOnly To { get; init; }
}

public sealed record CopyWeekResultDto
{
    public required int Added { get; init; }
}

public sealed record AttendanceRowDto
{
    public required int EmployeeId { get; init; }

    public required string Name { get; init; }

    public string? Position { get; init; }

    /// <summary><c>yyyy-MM-dd</c>.</summary>
    public required string Day { get; init; }

    /// <summary>The shift on the rota that day (null: day off).</summary>
    public RotaEntryDto? Shift { get; init; }

    /// <summary><c>present</c>, <c>absent</c>, <c>leave</c>, <c>sick</c>, or null when nothing is recorded.</summary>
    public string? Status { get; init; }

    /// <summary>Local <c>HH:mm</c>.</summary>
    public string? ClockIn { get; init; }

    /// <summary>Local <c>HH:mm</c>; null while still at work.</summary>
    public string? ClockOut { get; init; }

    /// <summary>They left the day after (a night shift).</summary>
    public required bool ClockOutNextDay { get; init; }

    public string? Notes { get; init; }

    /// <summary>Minutes after the shift's start they came in (null: no shift or not present).</summary>
    public int? LateMinutes { get; init; }

    /// <summary>Clock-in to clock-out (null until they clock out).</summary>
    public int? WorkedMinutes { get; init; }

    /// <summary>Clocked in and not out yet.</summary>
    public required bool AtWork { get; init; }

    /// <summary>Documents kept with the day (medical report, justification).</summary>
    public required int AttachmentCount { get; init; }
}

public sealed record AttendanceAttachmentDto
{
    public required int Id { get; init; }

    public required string FileName { get; init; }

    /// <summary><c>image/jpeg</c>, <c>image/png</c>, <c>image/webp</c> or <c>application/pdf</c>.</summary>
    public required string ContentType { get; init; }

    public required long SizeBytes { get; init; }

    public string? Note { get; init; }

    public string? AddedBy { get; init; }

    public required DateTime CreatedAt { get; init; }

    /// <summary>Where the file itself is served (inline).</summary>
    public required string Url { get; init; }
}

public sealed class AttendanceAttachmentForm
{
    public IFormFile? File { get; set; }

    public string? Note { get; set; }
}

public sealed record AttendanceDayDto
{
    /// <summary><c>yyyy-MM-dd</c>.</summary>
    public required string Day { get; init; }

    /// <summary>The day is today (clock in / clock out apply to it).</summary>
    public required bool IsToday { get; init; }

    public required IReadOnlyList<AttendanceRowDto> Rows { get; init; }
}

public sealed record AttendanceRequest
{
    /// <summary><c>present</c>, <c>absent</c>, <c>leave</c> or <c>sick</c>.</summary>
    [Required, RegularExpression("(?i)^(present|absent|leave|sick)$")]
    public required string Status { get; init; }

    /// <summary>Local <c>HH:mm</c>; required when present.</summary>
    [RegularExpression(@"^\d{1,2}:\d{2}$")]
    public string? ClockIn { get; init; }

    /// <summary>Local <c>HH:mm</c>; empty while still at work, at or before the clock-in means the next day.</summary>
    [RegularExpression(@"^\d{1,2}:\d{2}$")]
    public string? ClockOut { get; init; }

    [StringLength(500)]
    public string? Notes { get; init; }
}

public sealed record AttendanceMonthRowDto
{
    public required int EmployeeId { get; init; }

    public required string Name { get; init; }

    public string? Position { get; init; }

    public required bool IsActive { get; init; }

    /// <summary>Days on the rota.</summary>
    public required int ScheduledDays { get; init; }

    public required int PresentDays { get; init; }

    public required int AbsentDays { get; init; }

    public required int LeaveDays { get; init; }

    public required int SickDays { get; init; }

    /// <summary>Days on the rota, before today, with nothing recorded.</summary>
    public required int MissingDays { get; init; }

    public required int LateDays { get; init; }

    public required int LateMinutes { get; init; }

    public required int WorkedMinutes { get; init; }

    /// <summary>The length of the shifts on the rota.</summary>
    public required int ScheduledMinutes { get; init; }
}

public sealed record AttendanceMonthDto
{
    public required string Month { get; init; }

    public required IReadOnlyList<AttendanceMonthRowDto> Rows { get; init; }
}

/// <summary>
/// Shifts, the rota (who works which shift on which day) and attendance (clock in / clock out, or absent, leave, sick), with lateness against
/// the rota and hours worked. Same permissions as the rest of the employees area. Refusals: 400 with a code (<c>bad_time</c>,
/// <c>bad_shift_times</c>, <c>unknown_shift</c>, <c>employee_left</c>, <c>already_clocked_in</c>, <c>still_clocked_in</c>,
/// <c>not_clocked_in</c>, <c>clock_in_required</c>, <c>future_date</c>, <c>future_time</c>, <c>bad_range</c>, <c>bad_month</c> ...).
/// </summary>
[Route("api/v1/employees")]
public sealed class AttendanceController : ApiControllerBase
{
    private readonly IAttendanceService _attendance;

    public AttendanceController(IAttendanceService attendance) => _attendance = attendance;

    // ---------------------------------------------------------------- shifts

    [HttpGet("shifts")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<IReadOnlyList<ShiftDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listShifts")]
    public async Task<IReadOnlyList<ShiftDto>> Shifts([FromQuery] bool includeInactive = false)
        => (await _attendance.ListShiftsAsync(includeInactive)).Select(ToDto).ToList();

    [HttpPost("shifts")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<ShiftDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createShift")]
    public Task<ActionResult<ShiftDto>> CreateShift(ShiftRequest request)
        => Run(async () => (ActionResult<ShiftDto>)StatusCode(StatusCodes.Status201Created, ToDto(await _attendance.CreateShiftAsync(Input(request)))));

    [HttpPut("shifts/{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<ShiftDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "updateShift")]
    public Task<ActionResult<ShiftDto>> UpdateShift(int id, ShiftRequest request)
        => Run(async () => await _attendance.UpdateShiftAsync(id, Input(request)) is { } s ? ToDto(s) : (ActionResult<ShiftDto>)NotFound());

    // ---------------------------------------------------------------- rota

    /// <summary>The rota from <c>from</c> to <c>to</c> (<c>yyyy-MM-dd</c>, at most 62 days).</summary>
    [HttpGet("rota")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<IReadOnlyList<RotaEntryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getRota")]
    public Task<ActionResult<IReadOnlyList<RotaEntryDto>>> Rota([FromQuery, Required] DateOnly from, [FromQuery, Required] DateOnly to)
        => Run(async () => (ActionResult<IReadOnlyList<RotaEntryDto>>)(await _attendance.RotaAsync(from, to)).Select(ToDto).ToList());

    /// <summary>Puts the employee on a shift that day, or gives them the day off (<c>shiftId</c> null: 204).</summary>
    [HttpPut("{id:int}/rota/{day}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<RotaEntryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setRota")]
    public Task<ActionResult<RotaEntryDto>> SetRota(int id, DateOnly day, RotaRequest request)
        => Run(async () => await _attendance.SetRotaAsync(id, day, request.ShiftId) switch
        {
            null => (ActionResult<RotaEntryDto>)NotFound(),
            { Entry: null } => NoContent(),
            { Entry: { } entry } => ToDto(entry),
        });

    /// <summary>Copies a week of the rota onto another, filling only the days with nothing set.</summary>
    [HttpPost("rota/copy-week")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<CopyWeekResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "copyRotaWeek")]
    public Task<ActionResult<CopyWeekResultDto>> CopyWeek(CopyWeekRequest request)
        => Run(async () => (ActionResult<CopyWeekResultDto>)new CopyWeekResultDto { Added = await _attendance.CopyWeekAsync(request.From, request.To) });

    // ---------------------------------------------------------------- attendance

    /// <summary>Every employee on <c>day</c> (default today): their shift, whether they came, when they clocked in and out.</summary>
    [HttpGet("attendance")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<AttendanceDayDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getAttendanceDay")]
    public async Task<AttendanceDayDto> Day([FromQuery] DateOnly? day)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var d = day ?? today;
        return new AttendanceDayDto { Day = Text(d), IsToday = d == today, Rows = (await _attendance.DayAsync(d)).Select(ToDto).ToList() };
    }

    /// <summary>Every employee's month (<c>month</c> = <c>yyyy-MM</c>, default this month): days worked, absent, late, hours.</summary>
    [HttpGet("attendance/month")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<AttendanceMonthDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getAttendanceMonth")]
    public Task<ActionResult<AttendanceMonthDto>> Month([FromQuery] string? month)
    {
        var m = string.IsNullOrWhiteSpace(month) ? DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture) : month.Trim();
        return Run(async () => (ActionResult<AttendanceMonthDto>)new AttendanceMonthDto
        {
            Month = m,
            Rows = (await _attendance.MonthAsync(m)).Select(r => new AttendanceMonthRowDto
            {
                EmployeeId = r.EmployeeId, Name = r.Name, Position = r.Position, IsActive = r.IsActive, ScheduledDays = r.ScheduledDays,
                PresentDays = r.PresentDays, AbsentDays = r.AbsentDays, LeaveDays = r.LeaveDays, SickDays = r.SickDays, MissingDays = r.MissingDays,
                LateDays = r.LateDays, LateMinutes = r.LateMinutes, WorkedMinutes = r.WorkedMinutes, ScheduledMinutes = r.ScheduledMinutes,
            }).ToList(),
        });
    }

    /// <summary>One employee's days in the month (<c>yyyy-MM</c>) that have a shift or a record, oldest first.</summary>
    [HttpGet("{id:int}/attendance")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<IReadOnlyList<AttendanceRowDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "listEmployeeAttendance")]
    public Task<ActionResult<IReadOnlyList<AttendanceRowDto>>> EmployeeMonth(int id, [FromQuery, Required] string month)
        => Run(async () => await _attendance.EmployeeMonthAsync(id, month) is { } rows
            ? rows.Select(ToDto).ToList()
            : (ActionResult<IReadOnlyList<AttendanceRowDto>>)NotFound());

    [HttpPost("{id:int}/clock-in")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<AttendanceRowDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "clockIn")]
    public Task<ActionResult<AttendanceRowDto>> ClockIn(int id)
        => Run(async () => await _attendance.ClockInAsync(id, CurrentUserId) is { } r ? ToDto(r) : (ActionResult<AttendanceRowDto>)NotFound());

    [HttpPost("{id:int}/clock-out")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<AttendanceRowDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "clockOut")]
    public Task<ActionResult<AttendanceRowDto>> ClockOut(int id)
        => Run(async () => await _attendance.ClockOutAsync(id, CurrentUserId) is { } r ? ToDto(r) : (ActionResult<AttendanceRowDto>)NotFound());

    /// <summary>Writes what the employee did on <c>day</c> (present with times, absent, leave or sick), replacing what was there.</summary>
    [HttpPut("{id:int}/attendance/{day}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<AttendanceRowDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "recordAttendance")]
    public Task<ActionResult<AttendanceRowDto>> Record(int id, DateOnly day, AttendanceRequest request)
        => Run(async () =>
        {
            var input = new AttendanceInput(Enum.Parse<AttendanceStatus>(request.Status, ignoreCase: true), request.ClockIn, request.ClockOut, request.Notes);
            return await _attendance.RecordAsync(id, day, input, CurrentUserId) is { } r ? ToDto(r) : (ActionResult<AttendanceRowDto>)NotFound();
        });

    /// <summary>Removes what was recorded for the employee on <c>day</c>.</summary>
    [HttpDelete("{id:int}/attendance/{day}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "clearAttendance")]
    public async Task<IActionResult> Clear(int id, DateOnly day)
        => await _attendance.ClearAsync(id, day, CurrentUserId) ? NoContent() : NotFound();

    // ---------------------------------------------------------------- documents

    /// <summary>The documents kept with the employee's day (a medical report, a justification), oldest first. 404 when nothing is recorded.</summary>
    [HttpGet("{id:int}/attendance/{day}/attachments")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<IReadOnlyList<AttendanceAttachmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "listAttendanceAttachments")]
    public async Task<ActionResult<IReadOnlyList<AttendanceAttachmentDto>>> Attachments(int id, DateOnly day)
        => await _attendance.AttachmentsAsync(id, day) is { } files ? files.Select(ToDto).ToList() : NotFound();

    /// <summary>Keeps a document with the employee's recorded day (multipart: <c>file</c>, optional <c>note</c>): a picture or PDF up to 5 MB.</summary>
    [HttpPost("{id:int}/attendance/{day}/attachments")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(KeptFilesLimit)]
    [ProducesResponseType<AttendanceAttachmentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addAttendanceAttachment")]
    public async Task<ActionResult<AttendanceAttachmentDto>> AddAttachment(int id, DateOnly day, [FromForm] AttendanceAttachmentForm form)
    {
        if (form.File is not { } file) return ValidationFailure("file", "Choose a file to keep with the day.");
        if (file.Length > Application.Services.Files.KeptFiles.MaxBytes)
            return Failure(StatusCodes.Status400BadRequest, "file_too_big", "The file is bigger than 5 MB. Take the photo at a lower resolution or scan to PDF.");
        try
        {
            await using var stream = file.OpenReadStream();
            var saved = await _attendance.AddAttachmentAsync(id, day, file.FileName, stream, form.Note, CurrentUserId, User.FindFirstValue(ClaimTypes.Name));
            return saved is null ? NotFound() : StatusCode(StatusCodes.Status201Created, ToDto(saved));
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    /// <summary>The document itself, inline (a picture or PDF opens in the browser; the download keeps its name).</summary>
    [HttpGet("{id:int}/attendance/{day}/attachments/{attachmentId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [Produces("application/octet-stream", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getAttendanceAttachment")]
    public async Task<IActionResult> Attachment(int id, DateOnly day, int attachmentId)
    {
        if (await _attendance.AttachmentAsync(id, day, attachmentId) is not { } file) return NotFound();
        Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = file.Info.FileName }.ToString();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Content, file.Info.ContentType);
    }

    /// <summary>Removes the document for good.</summary>
    [HttpDelete("{id:int}/attendance/{day}/attachments/{attachmentId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "removeAttendanceAttachment")]
    public async Task<IActionResult> RemoveAttachment(int id, DateOnly day, int attachmentId)
        => await _attendance.RemoveAttachmentAsync(id, day, attachmentId, CurrentUserId) ? NoContent() : NotFound();

    // ---------------------------------------------------------------- helpers

    private const long KeptFilesLimit = Application.Services.Files.KeptFiles.MaxBytes + 64 * 1024;

    private static AttendanceAttachmentDto ToDto(AttendanceAttachmentInfo a) => new()
    {
        Id = a.Id, FileName = a.FileName, ContentType = a.ContentType, SizeBytes = a.SizeBytes, Note = a.Note, AddedBy = a.AddedBy,
        CreatedAt = DateTime.SpecifyKind(a.CreatedAtUtc, DateTimeKind.Utc),
        Url = $"/api/v1/employees/{a.EmployeeId}/attendance/{Text(a.Day)}/attachments/{a.Id}",
    };

    private async Task<ActionResult<T>> Run<T>(Func<Task<ActionResult<T>>> action)
    {
        try
        {
            return await action();
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    private static ShiftInput Input(ShiftRequest r) => new(r.Name, r.Start, r.End, r.IsActive);

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static ShiftDto ToDto(Shift s) => new()
    {
        Id = s.Id, Name = s.Name, Start = ShiftTimes.Format(s.StartMinute), End = ShiftTimes.Format(s.EndMinute), LengthMinutes = s.LengthMinutes,
        IsActive = s.IsActive,
    };

    private static RotaEntryDto ToDto(RotaEntry e) => new()
    {
        EmployeeId = e.EmployeeId, Day = Text(e.Day), ShiftId = e.ShiftId, ShiftName = e.ShiftName,
        Start = ShiftTimes.Format(e.StartMinute), End = ShiftTimes.Format(e.EndMinute),
    };

    private static AttendanceRowDto ToDto(AttendanceDayRow r) => new()
    {
        EmployeeId = r.EmployeeId, Name = r.Name, Position = r.Position, Day = Text(r.Day),
        Shift = r.Shift is null ? null : ToDto(r.Shift),
        Status = r.Status?.ToString().ToLowerInvariant(),
        ClockIn = r.ClockIn, ClockOut = r.ClockOut, ClockOutNextDay = r.ClockOutNextDay, Notes = r.Notes,
        LateMinutes = r.LateMinutes, WorkedMinutes = r.WorkedMinutes, AtWork = r.AtWork, AttachmentCount = r.AttachmentCount,
    };
}
