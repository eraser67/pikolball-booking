using System.ComponentModel.DataAnnotations;

namespace PickleBallBooking.Models;

/// <summary>
/// A single tenant-managed Frequently Asked Question shown on the public homepage
/// (inside the existing "Frequently Asked Questions" accordion).
///
/// These rows are purely presentational: the fixed application-help answers the
/// platform guarantees (how to pay, how to check in, etc.) remain hard-coded so a
/// tenant can never remove them. Tenant FAQs are appended after those defaults and
/// are ordered by <see cref="DisplayOrder"/>.
///
/// Tenant-owned: OrganizationId is stamped by the DbContext write guard and the
/// entity has a global query filter, exactly like the other tenant-owned tables.
/// </summary>
public class FaqItem
{
    public int Id { get; set; }

    /// <summary>Stamped by the DbContext write guard. Never accepted from client input.</summary>
    public int OrganizationId { get; set; }

    /// <summary>The question text shown as the accordion header.</summary>
    [Required]
    [MaxLength(200)]
    public string Question { get; set; } = string.Empty;

    /// <summary>The answer shown when the accordion item is expanded.</summary>
    [Required]
    [MaxLength(1000)]
    public string Answer { get; set; } = string.Empty;

    /// <summary>Sort order (lower = shown first).</summary>
    public int DisplayOrder { get; set; }

    /// <summary>When false, the FAQ is hidden from the homepage but kept for later.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
