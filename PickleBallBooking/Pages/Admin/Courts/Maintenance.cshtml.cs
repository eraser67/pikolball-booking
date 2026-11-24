using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PickleBallBooking.Data;
using PickleBallBooking.Models;
using PickleBallBooking.Services;

namespace PickleBallBooking.Pages.Admin.Courts;

[Authorize(Policy = TenantAdminAuthorization.TenantAdminPolicy)]
public class MaintenanceModel : PageModel
{
    private readonly ICourtService _courtService;
    private readonly ITimeSlotService _timeSlotService;
    private readonly ApplicationDbContext _context;

    public MaintenanceModel(ICourtService courtService, ITimeSlotService timeSlotService, ApplicationDbContext context)
    {
        _courtService = courtService;
        _timeSlotService = timeSlotService;
        _context = context;
    }

    [BindProperty(SupportsGet = true)]
    public int? SelectedCourtId { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly Date { get; set; } = AppClock.TodayLocal;

    public List<Court> Courts { get; set; } = new();

    public List<TimeSlot> TimeSlots { get; set; } = new();

    /// <summary>
    /// Per-court maintenance status: Courts[i][j] = true means TimeSlots[j] is in maintenance for Courts[i]
    /// </summary>
    public Dictionary<(int CourtId, int TimeSlotId), CourtTimeSlotStatus> MaintenanceMatrix { get; set; } = new();

    /// <summary>
    /// Maintenance notes per court and time slot.
    /// </summary>
    public Dictionary<(int CourtId, int TimeSlotId), string?> MaintenanceNotes { get; set; } = new();

    /// <summary>
    /// Active and upcoming date-specific scheduled maintenance windows for the venue's courts.
    /// </summary>
    public List<CourtMaintenanceSchedule> ScheduledMaintenances { get; set; } = new();

    /// <summary>
    /// Input model for scheduling a new date-specific maintenance window.
    /// </summary>
    [BindProperty]
    public ScheduleMaintenanceInput NewSchedule { get; set; } = new();

    /// <summary>
    /// Populated when a proposed scheduled maintenance conflicts with existing active customer reservations.
    /// </summary>
    public List<ConflictingBookingView> Conflicts { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task OnGetAsync()
    {
        await LoadPageDataAsync();
    }

    private async Task LoadPageDataAsync()
    {
        Courts = await _courtService.GetAllAsync();
        TimeSlots = await _timeSlotService.GetActiveAsync();

        if (Date == default)
        {
            Date = AppClock.TodayLocal;
        }

        // Initialize default dates for the new schedule form if not set
        if (NewSchedule.StartDate == default)
        {
            NewSchedule.StartDate = AppClock.TodayLocal;
            NewSchedule.EndDate = AppClock.TodayLocal;
            NewSchedule.IsAllDay = true;
        }

        // Load recurring court-timeslot maintenance status
        var courtTimeSlots = await _context.CourtTimeSlots
            .Where(cts => !SelectedCourtId.HasValue || cts.CourtId == SelectedCourtId.Value)
            .ToListAsync();

        foreach (var cts in courtTimeSlots)
        {
            MaintenanceMatrix[(cts.CourtId, cts.TimeSlotId)] = cts.AvailabilityStatus;
            MaintenanceNotes[(cts.CourtId, cts.TimeSlotId)] = cts.MaintenanceNote;
        }

        // Load active and future scheduled date maintenance windows
        ScheduledMaintenances = await _context.CourtMaintenanceSchedules
            .Include(m => m.Court)
            .Where(m => !SelectedCourtId.HasValue || m.CourtId == SelectedCourtId.Value)
            .OrderBy(m => m.StartDate)
            .ThenBy(m => m.StartTime)
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostScheduleMaintenanceAsync()
    {
        if (NewSchedule.CourtId <= 0)
        {
            ErrorMessage = "Please select a court for scheduled maintenance.";
            await LoadPageDataAsync();
            return Page();
        }

        if (NewSchedule.EndDate < NewSchedule.StartDate)
        {
            ErrorMessage = "End date cannot be earlier than start date.";
            await LoadPageDataAsync();
            return Page();
        }

        if (NewSchedule.StartDate < AppClock.TodayLocal)
        {
            ErrorMessage = "Maintenance cannot be scheduled in the past.";
            await LoadPageDataAsync();
            return Page();
        }

        if (!NewSchedule.IsAllDay && NewSchedule.StartTime.HasValue && NewSchedule.EndTime.HasValue)
        {
            var endT = NewSchedule.EndTime.Value == TimeSpan.Zero ? TimeSpan.FromHours(24) : NewSchedule.EndTime.Value;
            if (endT <= NewSchedule.StartTime.Value)
            {
                ErrorMessage = "End time must be after start time.";
                await LoadPageDataAsync();
                return Page();
            }
        }

        var court = await _courtService.GetByIdAsync(NewSchedule.CourtId);
        if (court is null)
        {
            ErrorMessage = "Court not found.";
            await LoadPageDataAsync();
            return Page();
        }

        // Conflict check: see if any active customer bookings overlap this window
        var effStart = NewSchedule.IsAllDay ? TimeSpan.Zero : (NewSchedule.StartTime ?? TimeSpan.Zero);
        var effEnd = NewSchedule.IsAllDay || !NewSchedule.EndTime.HasValue || NewSchedule.EndTime.Value == TimeSpan.Zero
            ? TimeSpan.FromHours(24)
            : NewSchedule.EndTime.Value;

        var conflictingBookings = await _context.BookingTimeSlots
            .Include(bts => bts.Booking)
            .Include(bts => bts.TimeSlot)
            .Where(bts => bts.CourtId == NewSchedule.CourtId
                && bts.IsActive
                && bts.BookingDate >= NewSchedule.StartDate
                && bts.BookingDate <= NewSchedule.EndDate
                && bts.Booking.BookingStatus != BookingStatus.Cancelled
                && bts.TimeSlot.StartTime < effEnd
                && (bts.TimeSlot.EndTime == TimeSpan.Zero ? TimeSpan.FromHours(24) : bts.TimeSlot.EndTime) > effStart)
            .Select(bts => new ConflictingBookingView
            {
                BookingReference = bts.Booking.BookingReference,
                CustomerName = bts.Booking.CustomerName,
                CustomerPhone = bts.Booking.CustomerPhone,
                BookingDate = bts.BookingDate,
                StartTime = bts.TimeSlot.StartTime,
                EndTime = bts.TimeSlot.EndTime
            })
            .Distinct()
            .ToListAsync();

        if (conflictingBookings.Count > 0 && !NewSchedule.Force)
        {
            Conflicts = conflictingBookings;
            ErrorMessage = $"Cannot schedule maintenance: Found {conflictingBookings.Count} active customer booking(s) overlapping this window. Please review conflicts below.";
            await LoadPageDataAsync();
            return Page();
        }

        var schedule = new CourtMaintenanceSchedule
        {
            CourtId = NewSchedule.CourtId,
            StartDate = NewSchedule.StartDate,
            EndDate = NewSchedule.EndDate,
            StartTime = NewSchedule.IsAllDay ? null : NewSchedule.StartTime,
            EndTime = NewSchedule.IsAllDay ? null : NewSchedule.EndTime,
            Reason = string.IsNullOrWhiteSpace(NewSchedule.Reason) ? null : NewSchedule.Reason.Trim(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.CourtMaintenanceSchedules.Add(schedule);
        await _context.SaveChangesAsync();

        var timeRangeLabel = NewSchedule.IsAllDay ? "Full Day" : $"{AppClock.To12Hour(effStart)} – {AppClock.To12Hour(effEnd)}";
        StatusMessage = $"Scheduled maintenance successfully added for {court.Name} on {NewSchedule.StartDate:MMM dd, yyyy} ({timeRangeLabel}).";

        return RedirectToPage(new { selectedCourtId = SelectedCourtId, date = Date.ToString("yyyy-MM-dd") });
    }

    public async Task<IActionResult> OnPostDeleteScheduleAsync(int scheduleId)
    {
        var schedule = await _context.CourtMaintenanceSchedules
            .Include(m => m.Court)
            .FirstOrDefaultAsync(m => m.Id == scheduleId);

        if (schedule != null)
        {
            var courtName = schedule.Court.Name;
            var dateLabel = schedule.StartDate == schedule.EndDate
                ? schedule.StartDate.ToString("MMM dd, yyyy")
                : $"{schedule.StartDate:MMM dd} – {schedule.EndDate:MMM dd, yyyy}";

            _context.CourtMaintenanceSchedules.Remove(schedule);
            await _context.SaveChangesAsync();

            StatusMessage = $"Scheduled maintenance for {courtName} ({dateLabel}) removed. Court is now restored to normal availability.";
        }

        return RedirectToPage(new { selectedCourtId = SelectedCourtId, date = Date.ToString("yyyy-MM-dd") });
    }

    public async Task<IActionResult> OnPostToggleMaintenanceAsync(int courtId, int timeSlotId, string? note = null)
    {
        var courtTimeSlot = await _context.CourtTimeSlots
            .FirstOrDefaultAsync(cts => cts.CourtId == courtId && cts.TimeSlotId == timeSlotId);

        if (courtTimeSlot is null)
        {
            courtTimeSlot = new CourtTimeSlot
            {
                CourtId = courtId,
                TimeSlotId = timeSlotId,
                AvailabilityStatus = CourtTimeSlotStatus.Maintenance,
                MaintenanceNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.CourtTimeSlots.Add(courtTimeSlot);
        }
        else
        {
            if (courtTimeSlot.AvailabilityStatus == CourtTimeSlotStatus.Active)
            {
                courtTimeSlot.AvailabilityStatus = CourtTimeSlotStatus.Maintenance;
                courtTimeSlot.MaintenanceNote = string.IsNullOrWhiteSpace(note) ? courtTimeSlot.MaintenanceNote : note.Trim();
            }
            else
            {
                courtTimeSlot.AvailabilityStatus = CourtTimeSlotStatus.Active;
            }
            courtTimeSlot.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        var court = await _courtService.GetByIdAsync(courtId);
        var timeSlot = await _timeSlotService.GetByIdAsync(timeSlotId);

        var slotLabel = timeSlot is null
            ? "(unknown)"
            : AppClock.To12HourRange(timeSlot.StartTime, timeSlot.EndTime);
        StatusMessage = $"{court?.Name} at {slotLabel} is now {courtTimeSlot.AvailabilityStatus}.";

        return RedirectToPage(new { selectedCourtId = SelectedCourtId, date = Date.ToString("yyyy-MM-dd") });
    }

    public async Task<IActionResult> OnPostSaveSlotStatusAsync(int courtId, int timeSlotId, CourtTimeSlotStatus status, string? note = null)
    {
        var courtTimeSlot = await _context.CourtTimeSlots
            .FirstOrDefaultAsync(cts => cts.CourtId == courtId && cts.TimeSlotId == timeSlotId);

        var cleanedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        if (courtTimeSlot is null)
        {
            courtTimeSlot = new CourtTimeSlot
            {
                CourtId = courtId,
                TimeSlotId = timeSlotId,
                AvailabilityStatus = status,
                MaintenanceNote = cleanedNote,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.CourtTimeSlots.Add(courtTimeSlot);
        }
        else
        {
            courtTimeSlot.AvailabilityStatus = status;
            courtTimeSlot.MaintenanceNote = cleanedNote;
            courtTimeSlot.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        var court = await _courtService.GetByIdAsync(courtId);
        var timeSlot = await _timeSlotService.GetByIdAsync(timeSlotId);

        var slotLabel = timeSlot is null
            ? "(unknown)"
            : AppClock.To12HourRange(timeSlot.StartTime, timeSlot.EndTime);
        StatusMessage = $"{court?.Name} at {slotLabel} updated to {courtTimeSlot.AvailabilityStatus}.";

        return RedirectToPage(new { selectedCourtId = SelectedCourtId, date = Date.ToString("yyyy-MM-dd") });
    }

    public class ScheduleMaintenanceInput
    {
        [Required]
        public int CourtId { get; set; }

        [Required]
        public DateOnly StartDate { get; set; }

        [Required]
        public DateOnly EndDate { get; set; }

        public bool IsAllDay { get; set; } = true;

        public TimeSpan? StartTime { get; set; } = new TimeSpan(8, 0, 0);

        public TimeSpan? EndTime { get; set; } = new TimeSpan(17, 0, 0);

        [MaxLength(500)]
        public string? Reason { get; set; }

        public bool Force { get; set; } = false;
    }

    public class ConflictingBookingView
    {
        public string BookingReference { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public string CustomerPhone { get; set; } = string.Empty;
        public DateOnly BookingDate { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
    }
}
