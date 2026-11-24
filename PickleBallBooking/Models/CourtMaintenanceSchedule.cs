using System.ComponentModel.DataAnnotations;

namespace PickleBallBooking.Models;

/// <summary>
/// Represents a scheduled date-specific or date-range maintenance window for a court.
/// Unlike standing daily CourtTimeSlots, this applies only to the specific calendar date(s)
/// and time range defined, leaving all other dates fully available.
/// </summary>
public class CourtMaintenanceSchedule
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    public int CourtId { get; set; }

    /// <summary>The start date of the maintenance window (inclusive).</summary>
    public DateOnly StartDate { get; set; }

    /// <summary>The end date of the maintenance window (inclusive).</summary>
    public DateOnly EndDate { get; set; }

    /// <summary>
    /// Optional daily start time of maintenance (e.g. 08:00:00).
    /// Null means full-day maintenance from 00:00:00.
    /// </summary>
    public TimeSpan? StartTime { get; set; }

    /// <summary>
    /// Optional daily end time of maintenance (e.g. 17:00:00).
    /// Null means full-day maintenance until 24:00:00.
    /// </summary>
    public TimeSpan? EndTime { get; set; }

    /// <summary>
    /// Reason or description of the maintenance (e.g. "Net Replacement & Acrylic Resurfacing").
    /// Displayed to players and staff when viewing court availability.
    /// </summary>
    [MaxLength(500)]
    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public Court Court { get; set; } = null!;

    public Organization Organization { get; set; } = null!;
}
