using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PickleBallBooking.Models;
using PickleBallBooking.Services;

namespace PickleBallBooking.Data;

/// <summary>
/// EF Core database context for the Pickleball Booking System.
/// </summary>
public class ApplicationDbContext : IdentityDbContext<IdentityUser>
{
    /// <summary>
    /// The current request's tenant context (Phase 21). It drives the global query
    /// filters that isolate tenant-owned data. When it is <c>null</c> or unresolved,
    /// the filters match nothing, so tenant-owned data is never leaked.
    ///
    /// The interface (not the concrete type) is held so tests can supply a simple
    /// stub. A mutable <see cref="TenantContext"/> is resolved from DI at runtime,
    /// which lets the captured reference reflect the current request's organization.
    /// </summary>
    private readonly ITenantContext? _tenantContext;

        /// <summary>
    /// The current organization id used by the global query filters. <c>null</c>
    /// means "no tenant" and causes tenant-owned queries to return no rows.
    /// </summary>
    public int? CurrentOrganizationId => _tenantContext?.OrganizationId;

        /// <summary>
    /// Binds this context to an organization. Intended for tests and for startup
    /// seeding scopes, which construct the context before any HTTP request exists.
    /// Normal application code must never call this - the tenant is resolved from
    /// the authenticated user (or the anonymous Pikolball fallback) by middleware.
    /// </summary>
    public void SetTenantOrganizationId(int organizationId)
    {
        if (_tenantContext is TenantContext mutable)
        {
            mutable.OrganizationId = organizationId;
        }
    }


    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : this(options, tenantContext: null)
    {
    }

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ITenantContext? tenantContext)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    public DbSet<Court> Courts => Set<Court>();

    public DbSet<TimeSlot> TimeSlots => Set<TimeSlot>();

    public DbSet<Pricing> Pricings => Set<Pricing>();

    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<BookingTimeSlot> BookingTimeSlots => Set<BookingTimeSlot>();

    public DbSet<CourtTimeSlot> CourtTimeSlots => Set<CourtTimeSlot>();

    /// <summary>Scheduled date-specific and date-range maintenance windows for courts.</summary>
    public DbSet<CourtMaintenanceSchedule> CourtMaintenanceSchedules => Set<CourtMaintenanceSchedule>();

    public DbSet<Organization> Organizations => Set<Organization>();

    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();

    // Phase 25: payment tables
    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<OrganizationPaymentSettings> OrganizationPaymentSettings => Set<OrganizationPaymentSettings>();

    /// <summary>Tenant-configured payment options (GCash, Maya, Bank QR, etc.). Each has its own QR image.</summary>
    public DbSet<TenantPaymentOption> TenantPaymentOptions => Set<TenantPaymentOption>();

        /// <summary>Tenant-specific time slot status overrides (Active/Inactive per tenant).</summary>
    public DbSet<TenantTimeSlot> TenantTimeSlots => Set<TenantTimeSlot>();

    /// <summary>
    /// Tenant-managed homepage FAQ entries, appended after the fixed app-help FAQs.
    /// </summary>
    public DbSet<FaqItem> FaqItems => Set<FaqItem>();

    // Phase 26: subscription tables (global — no tenant query filter)
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    // Phase 32: player profile (global — no tenant query filter).
    // The player identity belongs to the platform, not to any single tenant.
    public DbSet<PlayerProfile> PlayerProfiles => Set<PlayerProfile>();

    // Phase 33: activities (tenant-owned).
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<ActivityCourt> ActivityCourts => Set<ActivityCourt>();

    // Phase 34: activity RSVPs and waitlist (tenant-owned).
    public DbSet<ActivityRsvp> ActivityRsvps => Set<ActivityRsvp>();

    // Phase 35: recurring activity series (tenant-owned).
    public DbSet<ActivitySeries> ActivitySeries => Set<ActivitySeries>();

    // Phase 36: in-app player notifications (global — no tenant filter; player identity is platform-level).
    public DbSet<AppNotification> AppNotifications => Set<AppNotification>();

    // Phase 39: activity court assignments (tenant-owned).
    public DbSet<ActivityCourtAssignment> ActivityCourtAssignments => Set<ActivityCourtAssignment>();

    // Phase 40: round robin events, matches, and byes (tenant-owned).
    public DbSet<RoundRobinEvent> RoundRobinEvents => Set<RoundRobinEvent>();
    public DbSet<RoundRobinMatch> RoundRobinMatches => Set<RoundRobinMatch>();
    public DbSet<RoundRobinBye> RoundRobinByes => Set<RoundRobinBye>();

    // Phase 41: match score audit logs (tenant-owned).
    public DbSet<MatchScoreAudit> MatchScoreAudits => Set<MatchScoreAudit>();

    // Platform-level settings (global — single row, no tenant filter).
    public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();

    /// <summary>
    /// The set of tenant-owned entity CLR types. Used by the write guard below so a
    /// single implementation covers every tenant-owned entity.
    /// </summary>
    private static readonly HashSet<Type> TenantOwnedTypes = new()
    {
        typeof(Court),
        typeof(Booking),
        typeof(Pricing),
        typeof(CourtTimeSlot),
        typeof(BookingTimeSlot),
        typeof(Payment),
        typeof(OrganizationPaymentSettings),
        // Phase 33
        typeof(Activity),
        typeof(ActivityCourt),
        // Phase 34
        typeof(ActivityRsvp),
        // Phase 35
        typeof(ActivitySeries),
        // Phase 39
        typeof(ActivityCourtAssignment),
        // Phase 40
        typeof(RoundRobinEvent),
        typeof(RoundRobinMatch),
        typeof(RoundRobinBye),
        // Phase 41
        typeof(MatchScoreAudit),
        // Tenant payment options (multi-method support)
        typeof(TenantPaymentOption),
        // Tenant-specific time slot status overrides
        typeof(TenantTimeSlot),
                // Scheduled date-specific court maintenance
        typeof(CourtMaintenanceSchedule),
        // Tenant-managed homepage FAQs
        typeof(FaqItem),
    };

    public override int SaveChanges()
    {
        GuardTenantWrites();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        GuardTenantWrites();
        return base.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// When true, tenant write guard checks are bypassed. Used for customer-facing
    /// operations (such as payment creation or submission via booking reference)
    /// that must write or update a tenant-owned record without an ambient tenant context.
    /// </summary>
    public bool SuppressTenantWriteGuard { get; set; }

    /// <summary>
    /// Phase 21 write protection.
    ///
    /// 1. Newly-added tenant-owned entities are automatically stamped with the
    ///    current organization id. Callers cannot choose the tenant: an
    ///    OrganizationId they set is overwritten with the resolved tenant.
    /// 2. Any tenant-owned entity being added/modified/deleted that does not belong
    ///    to the current organization is rejected (cross-tenant write protection).
    /// 3. When no tenant is resolved, tenant-owned writes are rejected outright.
    ///
    /// This runs on every save, so it also catches writes performed through any
    /// service, page handler, or seeder that goes through the context.
    /// </summary>
    private void GuardTenantWrites()
    {
        if (SuppressTenantWriteGuard)
        {
            return;
        }

        var current = CurrentOrganizationId;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (!TenantOwnedTypes.Contains(entry.Entity.GetType()))
            {
                continue;
            }

            var organizationEntry = entry.Property(nameof(Court.OrganizationId));

            // Added / Modified / Deleted of another tenant's row is never allowed.
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                if (entry.State == EntityState.Added)
                {
                    // Stamp with the resolved tenant; ignore any caller-supplied value.
                    if (current is null)
                    {
                        throw new InvalidOperationException(
                            "Cannot save tenant-owned data because no organization is resolved for the current request.");
                    }

                    organizationEntry.CurrentValue = current.Value;
                    continue;
                }

                // Modified / Deleted: the loaded entity must belong to the current tenant.
                var existingOrgId = (int)(organizationEntry.OriginalValue ?? 0);
                if (current is null || existingOrgId != current.Value)
                {
                    throw new InvalidOperationException(
                        "Cannot modify or delete data that belongs to another organization.");
                }
            }
        }
    }


    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Configure Booking entity
        modelBuilder.Entity<Booking>(entity =>
        {
            entity.HasIndex(b => b.BookingReference).IsUnique();

            // Range-friendly query index for overlap checks and availability lookups.
            entity.HasIndex(b => new { b.CourtId, b.BookingDate, b.StartTime, b.EndTime });

            entity.HasOne(b => b.Court)
                .WithMany()
                .HasForeignKey(b => b.CourtId)
                .OnDelete(DeleteBehavior.Restrict);

            // Tenant relationship. Restrict prevents deleting an organization that
            // still owns bookings.
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(b => b.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Configure BookingTimeSlot relationship
            entity.HasMany(b => b.TimeSlots)
                .WithOne(bts => bts.Booking)
                .HasForeignKey(bts => bts.BookingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Configure BookingTimeSlot entity
        modelBuilder.Entity<BookingTimeSlot>(entity =>
        {
            entity.HasKey(bts => bts.Id);

            // Unique constraint: prevent duplicate (OrganizationId, CourtId, BookingDate, TimeSlotId)
            // for active bookings. This prevents double-booking at the database level with
            // transactional safety, scoped per organization.
            entity.HasIndex(bts => new { bts.OrganizationId, bts.CourtId, bts.BookingDate, bts.TimeSlotId })
                .IsUnique()
                .HasFilter("\"IsActive\" = true")
                .HasDatabaseName("IX_BookingTimeSlot_OrganizationId_CourtId_BookingDate_TimeSlotId_Active");

            // Index on BookingId for fast lookups of all slots in a booking
            entity.HasIndex(bts => bts.BookingId)
                .HasDatabaseName("IX_BookingTimeSlot_BookingId");

            // Index on TimeSlotId for availability queries
            entity.HasIndex(bts => bts.TimeSlotId)
                .HasDatabaseName("IX_BookingTimeSlot_TimeSlotId");

            // Index for availability queries: find booked slots for a court on a date
            entity.HasIndex(bts => new { bts.CourtId, bts.BookingDate, bts.IsActive })
                .HasDatabaseName("IX_BookingTimeSlot_CourtId_BookingDate_IsActive");

            // FK to Booking (already configured on Booking side)
            entity.HasOne(bts => bts.Booking)
                .WithMany(b => b.TimeSlots)
                .HasForeignKey(bts => bts.BookingId)
                .OnDelete(DeleteBehavior.Cascade);

            // FK to TimeSlot
            entity.HasOne(bts => bts.TimeSlot)
                .WithMany()
                .HasForeignKey(bts => bts.TimeSlotId)
                .OnDelete(DeleteBehavior.Restrict);

            // Tenant relationship. Restrict prevents deleting an organization that
            // still owns booking time slots.
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(bts => bts.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure CourtTimeSlot entity
        modelBuilder.Entity<CourtTimeSlot>(entity =>
        {
            entity.HasKey(cts => cts.Id);

            // Unique constraint: one court can have each time slot status defined only once,
            // scoped per organization so separate organizations can have their own
            // Court/TimeSlot combinations.
            entity.HasIndex(cts => new { cts.OrganizationId, cts.CourtId, cts.TimeSlotId })
                .IsUnique()
                .HasDatabaseName("IX_CourtTimeSlot_OrganizationId_CourtId_TimeSlotId");

            // FK to Court
            entity.HasOne(cts => cts.Court)
                .WithMany()
                .HasForeignKey(cts => cts.CourtId)
                .OnDelete(DeleteBehavior.Cascade);

            // FK to TimeSlot
            entity.HasOne(cts => cts.TimeSlot)
                .WithMany()
                .HasForeignKey(cts => cts.TimeSlotId)
                .OnDelete(DeleteBehavior.Cascade);

            // Tenant relationship. Restrict prevents deleting an organization that
            // still owns court time slot configuration.
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(cts => cts.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure Court entity
        modelBuilder.Entity<Court>(entity =>
        {
            // Tenant relationship. Restrict prevents deleting an organization that
            // still owns courts.
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure Pricing entity
        modelBuilder.Entity<Pricing>(entity =>
        {
            // Tenant relationship. Restrict prevents deleting an organization that
            // still owns pricing rules.
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(p => p.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure Organization entity
        modelBuilder.Entity<Organization>(entity =>
        {
            entity.HasKey(o => o.Id);

            entity.Property(o => o.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(o => o.Slug)
                .IsRequired()
                .HasMaxLength(100);

            // Slug is the future subdomain key and must be unique.
            entity.HasIndex(o => o.Slug).IsUnique();

            entity.Property(o => o.CustomDomain)
                .HasMaxLength(200);

            entity.HasIndex(o => o.CustomDomain)
                .IsUnique();

            entity.Property(o => o.Status).IsRequired();

            entity.Property(o => o.CreatedAt).IsRequired();

            entity.Property(o => o.UpdatedAt).IsRequired();
        });

        // Configure OrganizationMember entity
        modelBuilder.Entity<OrganizationMember>(entity =>
        {
            entity.HasKey(m => m.Id);

            entity.Property(m => m.UserId).IsRequired();

            entity.Property(m => m.Role).IsRequired();

            entity.Property(m => m.CreatedAt).IsRequired();

            // A user can belong to a given organization only once.
            entity.HasIndex(m => new { m.OrganizationId, m.UserId })
                .IsUnique()
                .HasDatabaseName("IX_OrganizationMember_OrganizationId_UserId");

            // Index for "which organizations does this user belong to" lookups.
            entity.HasIndex(m => m.UserId)
                .HasDatabaseName("IX_OrganizationMember_UserId");

            // Index for filtering members by organization and role.
            entity.HasIndex(m => new { m.OrganizationId, m.Role })
                .HasDatabaseName("IX_OrganizationMember_OrganizationId_Role");

            // FK to Organization. Restrict: deleting an organization must not silently
            // cascade-delete its membership records.
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(m => m.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            // FK to AspNetUsers. Restrict: membership rows must not be cascade-deleted
            // when an Identity user is deleted. This matches the existing Identity
            // design, where Identity's own claim/login/role tables cascade but domain
            // data does not.
            entity.HasOne<IdentityUser>()
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

                // NOTE: The PostgreSQL tenant-aware booking exclusion constraint
        // (EX_Bookings_NoOverlap on (OrganizationId WITH =, CourtId WITH =,
        // BookingPeriod WITH &&) WHERE "BookingStatus" <> 2) CANNOT be represented
        // by EF Core's model builder, so it is intentionally NOT configured here.
        // It must be created/dropped via raw migration SQL in Phase 20.4. The existing
        // BookingPeriod (stored tsrange) column and its PostgreSQL configuration are
        // preserved unchanged; this step neither removes nor weakens that constraint.

        // -------------------------------------------------------------------
        // Phase 21: tenant isolation via EF Core global query filters.
        //
        // Every tenant-owned entity is automatically scoped to the current
        // organization. When the tenant is unresolved (null), the predicate is
        // false and the entity is invisible - a safe-by-default posture.
        //
        // TimeSlot is global/shared and intentionally has NO filter.
        // Organization and OrganizationMember intentionally have NO filter: they
        // are governed by their own authorization/context rules (a user must be
        // able to read their own membership before a tenant can be resolved).
        // -------------------------------------------------------------------
        modelBuilder.Entity<Court>()
            .HasQueryFilter(c => CurrentOrganizationId != null && c.OrganizationId == CurrentOrganizationId);

        modelBuilder.Entity<Booking>()
            .HasQueryFilter(b => CurrentOrganizationId != null && b.OrganizationId == CurrentOrganizationId);

        modelBuilder.Entity<Pricing>()
            .HasQueryFilter(p => CurrentOrganizationId != null && p.OrganizationId == CurrentOrganizationId);

        modelBuilder.Entity<CourtTimeSlot>()
            .HasQueryFilter(cts => CurrentOrganizationId != null && cts.OrganizationId == CurrentOrganizationId);

        modelBuilder.Entity<BookingTimeSlot>()
            .HasQueryFilter(bts => CurrentOrganizationId != null && bts.OrganizationId == CurrentOrganizationId);

        modelBuilder.Entity<CourtMaintenanceSchedule>(entity =>
        {
            entity.HasQueryFilter(m => CurrentOrganizationId != null && m.OrganizationId == CurrentOrganizationId);

            entity.HasOne(m => m.Court)
                .WithMany()
                .HasForeignKey(m => m.CourtId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.Organization)
                .WithMany()
                .HasForeignKey(m => m.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Phase 25: payment entity filters.
        modelBuilder.Entity<Payment>(entity =>
        {
            entity.HasQueryFilter(p => CurrentOrganizationId != null && p.OrganizationId == CurrentOrganizationId);

            entity.HasOne(p => p.Booking)
                .WithMany()
                .HasForeignKey(p => p.BookingId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(p => p.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(p => p.BookingId)
                .HasDatabaseName("IX_Payment_BookingId");

            entity.HasIndex(p => new { p.OrganizationId, p.PaymentStatus })
                .HasDatabaseName("IX_Payment_OrganizationId_Status");
        });

        modelBuilder.Entity<OrganizationPaymentSettings>(entity =>
        {
            entity.HasQueryFilter(s => CurrentOrganizationId != null && s.OrganizationId == CurrentOrganizationId);

            // One active settings record per organization.
            entity.HasIndex(s => s.OrganizationId)
                .IsUnique()
                .HasDatabaseName("IX_OrganizationPaymentSettings_OrganizationId");

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(s => s.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Tenant-configured payment options (GCash, Maya, Bank QR, etc.)
        modelBuilder.Entity<TenantPaymentOption>(entity =>
        {
            entity.HasQueryFilter(o => CurrentOrganizationId != null && o.OrganizationId == CurrentOrganizationId);

            entity.Property(o => o.Label).HasMaxLength(100).IsRequired();
            entity.Property(o => o.AccountName).HasMaxLength(100).IsRequired();
            entity.Property(o => o.AccountNumber).HasMaxLength(100);
            entity.Property(o => o.QRCodeImagePath).HasMaxLength(500);
            entity.Property(o => o.Instructions).HasMaxLength(1000);

            entity.HasIndex(o => new { o.OrganizationId, o.DisplayOrder })
                .HasDatabaseName("IX_TenantPaymentOption_OrgId_Order");

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(o => o.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Tenant-specific time slot status overrides (active/inactive per tenant).
        modelBuilder.Entity<TenantTimeSlot>(entity =>
        {
            entity.HasKey(tts => tts.Id);

            entity.HasIndex(tts => new { tts.OrganizationId, tts.TimeSlotId })
                .IsUnique()
                .HasDatabaseName("IX_TenantTimeSlot_OrganizationId_TimeSlotId");

            entity.HasOne(tts => tts.TimeSlot)
                .WithMany()
                .HasForeignKey(tts => tts.TimeSlotId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(tts => tts.Organization)
                .WithMany()
                .HasForeignKey(tts => tts.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(tts => CurrentOrganizationId != null && tts.OrganizationId == CurrentOrganizationId);
        });

        // Tenant-managed homepage FAQs (appended after the fixed app-help FAQs).
        modelBuilder.Entity<FaqItem>(entity =>
        {
            entity.HasKey(f => f.Id);

            entity.Property(f => f.Question).HasMaxLength(200).IsRequired();
            entity.Property(f => f.Answer).HasMaxLength(1000).IsRequired();

            entity.HasIndex(f => new { f.OrganizationId, f.DisplayOrder })
                .HasDatabaseName("IX_FaqItem_OrganizationId_DisplayOrder");

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(f => f.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(f => CurrentOrganizationId != null && f.OrganizationId == CurrentOrganizationId);
        });

        // Phase 26: subscription plan + subscription configuration.
        // SubscriptionPlans are global (no tenant filter) — platform-managed.
        // Subscriptions are also global: platform admins must read across tenants.
        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.HasKey(p => p.Id);

            entity.Property(p => p.Name)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(p => p.Price)
                .HasColumnType("numeric(10,2)");

            entity.HasIndex(p => p.Name)
                .IsUnique()
                .HasDatabaseName("IX_SubscriptionPlan_Name");
        });

        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.HasIndex(s => s.OrganizationId)
                .IsUnique()
                .HasDatabaseName("IX_Subscription_OrganizationId");

            entity.HasOne(s => s.Organization)
                .WithMany()
                .HasForeignKey(s => s.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(s => s.Plan)
                .WithMany(sp => sp.Subscriptions)
                .HasForeignKey(s => s.PlanId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Phase 32: PlayerProfile — global (no tenant query filter).
        modelBuilder.Entity<PlayerProfile>(entity =>
        {
            entity.HasKey(p => p.Id);

            entity.Property(p => p.UserId).IsRequired().HasMaxLength(450);
            entity.Property(p => p.FirstName).IsRequired().HasMaxLength(50);
            entity.Property(p => p.LastName).IsRequired().HasMaxLength(50);
            entity.Property(p => p.DisplayName).HasMaxLength(100);
            entity.Property(p => p.Mobile).HasMaxLength(20);
            entity.Property(p => p.Bio).HasMaxLength(500);
            entity.Property(p => p.Location).HasMaxLength(100);
            entity.Property(p => p.AdminNotes).HasMaxLength(500);

            entity.HasIndex(p => p.UserId)
                .IsUnique()
                .HasDatabaseName("IX_PlayerProfile_UserId");

            entity.HasIndex(p => p.CreatedByOrganizationId)
                .HasDatabaseName("IX_PlayerProfile_CreatedByOrganizationId");

            entity.HasOne<IdentityUser>()
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(p => p.CreatedByOrganizationId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Phase 33: Activity — tenant-owned.
        modelBuilder.Entity<Activity>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.Property(a => a.Name).IsRequired().HasMaxLength(150);
            entity.Property(a => a.Description).HasMaxLength(2000);
            entity.Property(a => a.PricePerPlayer).HasColumnType("numeric(8,2)");
            entity.Property(a => a.StartTime).HasColumnType("time without time zone");
            entity.Property(a => a.EndTime).HasColumnType("time without time zone");

            // Index: activities for a tenant on a specific date
            entity.HasIndex(a => new { a.OrganizationId, a.Date, a.Status })
                .HasDatabaseName("IX_Activity_OrganizationId_Date_Status");

            // Tenant FK
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(a => a.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Courts via join table
            entity.HasMany(a => a.ActivityCourts)
                .WithOne(ac => ac.Activity)
                .HasForeignKey(ac => ac.ActivityId)
                .OnDelete(DeleteBehavior.Cascade);

            // Tenant query filter
            entity.HasQueryFilter(a => CurrentOrganizationId != null && a.OrganizationId == CurrentOrganizationId);
        });

        // Phase 33: ActivityCourt join table — tenant-owned.
        modelBuilder.Entity<ActivityCourt>(entity =>
        {
            entity.HasKey(ac => ac.Id);

            // One court assigned to one activity only once per org
            entity.HasIndex(ac => new { ac.OrganizationId, ac.ActivityId, ac.CourtId })
                .IsUnique()
                .HasDatabaseName("IX_ActivityCourt_Org_Activity_Court");

            entity.HasOne(ac => ac.Activity)
                .WithMany(a => a.ActivityCourts)
                .HasForeignKey(ac => ac.ActivityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(ac => ac.Court)
                .WithMany()
                .HasForeignKey(ac => ac.CourtId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(ac => ac.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(ac => CurrentOrganizationId != null && ac.OrganizationId == CurrentOrganizationId);
        });

        // Phase 34: ActivityRsvp — tenant-owned.
        modelBuilder.Entity<ActivityRsvp>(entity =>
        {
            entity.HasKey(r => r.Id);

            entity.Property(r => r.UserId).IsRequired().HasMaxLength(450);
            entity.Property(r => r.Notes).HasMaxLength(500);

            // One RSVP entry per user per activity per tenant
            entity.HasIndex(r => new { r.OrganizationId, r.ActivityId, r.UserId })
                .IsUnique()
                .HasDatabaseName("IX_ActivityRsvp_Org_Activity_User");

            // Index for querying waitlist by order
            entity.HasIndex(r => new { r.ActivityId, r.Status, r.WaitlistPosition })
                .HasDatabaseName("IX_ActivityRsvp_Activity_Status_WaitlistPosition");

            // Index for customer dashboard queries
            entity.HasIndex(r => new { r.UserId, r.Status })
                .HasDatabaseName("IX_ActivityRsvp_UserId_Status");

            entity.HasOne(r => r.Activity)
                .WithMany(a => a.Rsvps)
                .HasForeignKey(r => r.ActivityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(r => r.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(r => CurrentOrganizationId != null && r.OrganizationId == CurrentOrganizationId);
        });

        // Phase 36: AppNotification — platform-level, user-scoped (no tenant query filter).
        modelBuilder.Entity<AppNotification>(entity =>
        {
            entity.HasKey(n => n.Id);

            entity.Property(n => n.UserId).IsRequired().HasMaxLength(450);
            entity.Property(n => n.Title).IsRequired().HasMaxLength(200);
            entity.Property(n => n.Body).HasMaxLength(500);
            entity.Property(n => n.ActionUrl).HasMaxLength(300);

            // Index for the player notification feed (most common query pattern)
            entity.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt })
                .HasDatabaseName("IX_AppNotification_UserId_IsRead_CreatedAt");

            entity.HasOne<Microsoft.AspNetCore.Identity.IdentityUser>()
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Phase 35: ActivitySeries — tenant-owned recurring template.
        modelBuilder.Entity<ActivitySeries>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.Property(s => s.Name).IsRequired().HasMaxLength(150);
            entity.Property(s => s.Description).HasMaxLength(2000);
            entity.Property(s => s.WeeklyDays).HasMaxLength(20);
            entity.Property(s => s.SpecificDates).HasMaxLength(2000);
            entity.Property(s => s.PricePerPlayer).HasColumnType("numeric(8,2)");
            entity.Property(s => s.OccurrenceStartTime).HasColumnType("time without time zone");
            entity.Property(s => s.OccurrenceEndTime).HasColumnType("time without time zone");

            // Index for querying active series for a tenant
            entity.HasIndex(s => new { s.OrganizationId, s.Status })
                .HasDatabaseName("IX_ActivitySeries_OrganizationId_Status");

            // Tenant FK
            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(s => s.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            // One-to-many: series -> occurrences (Activities)
            entity.HasMany(s => s.Occurrences)
                .WithOne(a => a.Series)
                .HasForeignKey(a => a.SeriesId)
                .OnDelete(DeleteBehavior.Restrict); // don't cascade-delete occurrences when series is deleted

            // Tenant query filter
            entity.HasQueryFilter(s => CurrentOrganizationId != null && s.OrganizationId == CurrentOrganizationId);
        });

        // Phase 39: ActivityCourtAssignment — tenant-owned.
        modelBuilder.Entity<ActivityCourtAssignment>(entity =>
        {
            entity.HasKey(ca => ca.Id);

            entity.Property(ca => ca.UserId).IsRequired().HasMaxLength(450);
            entity.Property(ca => ca.Notes).HasMaxLength(500);

            // One player per activity can only have one active court assignment
            entity.HasIndex(ca => new { ca.OrganizationId, ca.ActivityId, ca.ActivityRsvpId })
                .IsUnique()
                .HasDatabaseName("IX_ActivityCourtAssignment_Org_Activity_Rsvp");

            entity.HasIndex(ca => new { ca.OrganizationId, ca.ActivityId, ca.CourtId })
                .HasDatabaseName("IX_ActivityCourtAssignment_Org_Activity_Court");

            entity.HasOne(ca => ca.Activity)
                .WithMany(a => a.CourtAssignments)
                .HasForeignKey(ca => ca.ActivityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(ca => ca.Court)
                .WithMany()
                .HasForeignKey(ca => ca.CourtId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(ca => ca.ActivityRsvp)
                .WithOne(r => r.CourtAssignment)
                .HasForeignKey<ActivityCourtAssignment>(ca => ca.ActivityRsvpId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(ca => ca.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(ca => CurrentOrganizationId != null && ca.OrganizationId == CurrentOrganizationId);
        });

        // Phase 40: RoundRobinEvent — tenant-owned.
        modelBuilder.Entity<RoundRobinEvent>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.HasIndex(e => new { e.OrganizationId, e.ActivityId })
                .HasDatabaseName("IX_RoundRobinEvent_Org_Activity");

            entity.HasOne(e => e.Activity)
                .WithMany(a => a.RoundRobinEvents)
                .HasForeignKey(e => e.ActivityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(e => CurrentOrganizationId != null && e.OrganizationId == CurrentOrganizationId);
        });

        // Phase 40: RoundRobinMatch — tenant-owned.
        modelBuilder.Entity<RoundRobinMatch>(entity =>
        {
            entity.HasKey(m => m.Id);

            entity.HasIndex(m => new { m.OrganizationId, m.RoundRobinEventId, m.RoundNumber })
                .HasDatabaseName("IX_RoundRobinMatch_Org_Event_Round");

            entity.HasIndex(m => new { m.OrganizationId, m.CourtId })
                .HasDatabaseName("IX_RoundRobinMatch_Org_Court");

            entity.HasOne(m => m.RoundRobinEvent)
                .WithMany(e => e.Matches)
                .HasForeignKey(m => m.RoundRobinEventId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.Court)
                .WithMany()
                .HasForeignKey(m => m.CourtId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(m => m.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(m => CurrentOrganizationId != null && m.OrganizationId == CurrentOrganizationId);
        });

        // Phase 40: RoundRobinBye — tenant-owned.
        modelBuilder.Entity<RoundRobinBye>(entity =>
        {
            entity.HasKey(b => b.Id);

            entity.HasIndex(b => new { b.OrganizationId, b.RoundRobinEventId, b.RoundNumber })
                .HasDatabaseName("IX_RoundRobinBye_Org_Event_Round");

            entity.HasOne(b => b.RoundRobinEvent)
                .WithMany(e => e.Byes)
                .HasForeignKey(b => b.RoundRobinEventId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(b => b.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(b => CurrentOrganizationId != null && b.OrganizationId == CurrentOrganizationId);
        });

        // Phase 41: MatchScoreAudit — tenant-owned.
        modelBuilder.Entity<MatchScoreAudit>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.HasIndex(a => new { a.OrganizationId, a.RoundRobinMatchId })
                .HasDatabaseName("IX_MatchScoreAudit_Org_Match");

            entity.HasOne(a => a.Match)
                .WithMany(m => m.ScoreAudits)
                .HasForeignKey(a => a.RoundRobinMatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(a => a.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(a => CurrentOrganizationId != null && a.OrganizationId == CurrentOrganizationId);
        });
    }
}

