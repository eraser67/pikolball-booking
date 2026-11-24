using Microsoft.EntityFrameworkCore;
using PickleBallBooking.Data;
using PickleBallBooking.Models;
using PickleBallBooking.Pages.Admin.Courts;
using PickleBallBooking.Services;
using PickleBallBooking.Tests.Infrastructure;
using Xunit;

namespace PickleBallBooking.Tests;

public class CourtMaintenanceScheduleTests
{
    private const int TenantA = 1;
    private const int TenantB = 2;

    private static ApplicationDbContext CreateTestContext(string dbName, int orgId = TenantA)
    {
        var context = TestDbContextFactory.CreateInMemory(dbName, orgId);

        // Seed organizations
        if (!context.Organizations.Any(o => o.Id == TenantA))
        {
            context.Organizations.Add(new Organization
            {
                Id = TenantA,
                Name = "Tenant A Sports",
                Slug = "tenant-a",
                Status = OrganizationStatus.Active
            });
        }
        if (!context.Organizations.Any(o => o.Id == TenantB))
        {
            context.Organizations.Add(new Organization
            {
                Id = TenantB,
                Name = "Tenant B Sports",
                Slug = "tenant-b",
                Status = OrganizationStatus.Active
            });
        }

        // Seed 10 time slots (8:00 to 18:00)
        for (int i = 8; i < 18; i++)
        {
            var start = TimeSpan.FromHours(i);
            var end = TimeSpan.FromHours(i + 1);
            if (!context.TimeSlots.Any(ts => ts.Id == i))
            {
                context.TimeSlots.Add(new TimeSlot
                {
                    Id = i,
                    StartTime = start,
                    EndTime = end,
                    Status = TimeSlotStatus.Active
                });
            }
        }

        // Seed Courts for Tenant A
        context.Courts.Add(new Court
        {
            Id = 101,
            OrganizationId = TenantA,
            Name = "Court 1",
            Status = CourtStatus.Active
        });
        context.Courts.Add(new Court
        {
            Id = 102,
            OrganizationId = TenantA,
            Name = "Court 2",
            Status = CourtStatus.Active
        });

        // Seed Court for Tenant B
        context.Courts.Add(new Court
        {
            Id = 201,
            OrganizationId = TenantB,
            Name = "Tenant B Court 1",
            Status = CourtStatus.Active
        });

        context.SaveChanges();
        return context;
    }

    [Fact]
    public async Task DateSpecificMaintenance_FullDay_MarksAllSlotsAsMaintenance()
    {
        var db = Guid.NewGuid().ToString();
        using var context = CreateTestContext(db, TenantA);

        var maintenanceDate = AppClock.TodayLocal.AddDays(5);

        // Add full-day maintenance schedule for Court 101
        context.CourtMaintenanceSchedules.Add(new CourtMaintenanceSchedule
        {
            OrganizationId = TenantA,
            CourtId = 101,
            StartDate = maintenanceDate,
            EndDate = maintenanceDate,
            StartTime = null,
            EndTime = null,
            Reason = "Annual Court Resurfacing",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var bookingService = new BookingService(context);

        // Query slots on maintenance date for Court 101
        var slots = await bookingService.GetAvailableSlotsAsync(101, maintenanceDate);

        Assert.NotEmpty(slots);
        Assert.All(slots, s =>
        {
            Assert.True(s.IsMaintenance, $"Slot {s.TimeSlotId} should be in maintenance.");
            Assert.False(s.IsAvailable, $"Slot {s.TimeSlotId} should not be available.");
            Assert.Equal("Annual Court Resurfacing", s.MaintenanceNote);
        });

        // Other dates for Court 101 must remain available
        var otherDateSlots = await bookingService.GetAvailableSlotsAsync(101, maintenanceDate.AddDays(1));
        Assert.NotEmpty(otherDateSlots);
        Assert.All(otherDateSlots, s =>
        {
            Assert.False(s.IsMaintenance);
            Assert.True(s.IsAvailable);
        });

        // Court 102 on maintenanceDate must remain available
        var court2Slots = await bookingService.GetAvailableSlotsAsync(102, maintenanceDate);
        Assert.NotEmpty(court2Slots);
        Assert.All(court2Slots, s =>
        {
            Assert.False(s.IsMaintenance);
            Assert.True(s.IsAvailable);
        });
    }

    [Fact]
    public async Task DateSpecificMaintenance_PartialDay_OnlyBlocksOverlappingSlots()
    {
        var db = Guid.NewGuid().ToString();
        using var context = CreateTestContext(db, TenantA);

        var maintenanceDate = AppClock.TodayLocal.AddDays(3);

        // Scheduled window: 10:00 to 13:00 (covers 10-11, 11-12, 12-13)
        context.CourtMaintenanceSchedules.Add(new CourtMaintenanceSchedule
        {
            OrganizationId = TenantA,
            CourtId = 101,
            StartDate = maintenanceDate,
            EndDate = maintenanceDate,
            StartTime = new TimeSpan(10, 0, 0),
            EndTime = new TimeSpan(13, 0, 0),
            Reason = "Net replacement & line painting",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var bookingService = new BookingService(context);
        var slots = await bookingService.GetAvailableSlotsAsync(101, maintenanceDate);

        var slot8to9 = slots.First(s => s.StartTime == new TimeSpan(8, 0, 0));
        var slot9to10 = slots.First(s => s.StartTime == new TimeSpan(9, 0, 0));
        var slot10to11 = slots.First(s => s.StartTime == new TimeSpan(10, 0, 0));
        var slot11to12 = slots.First(s => s.StartTime == new TimeSpan(11, 0, 0));
        var slot12to13 = slots.First(s => s.StartTime == new TimeSpan(12, 0, 0));
        var slot13to14 = slots.First(s => s.StartTime == new TimeSpan(13, 0, 0));

        // Before maintenance window
        Assert.False(slot8to9.IsMaintenance);
        Assert.True(slot8to9.IsAvailable);
        Assert.False(slot9to10.IsMaintenance);
        Assert.True(slot9to10.IsAvailable);

        // Inside maintenance window
        Assert.True(slot10to11.IsMaintenance);
        Assert.False(slot10to11.IsAvailable);
        Assert.Equal("Net replacement & line painting", slot10to11.MaintenanceNote);

        Assert.True(slot11to12.IsMaintenance);
        Assert.False(slot11to12.IsAvailable);

        Assert.True(slot12to13.IsMaintenance);
        Assert.False(slot12to13.IsAvailable);

        // After maintenance window
        Assert.False(slot13to14.IsMaintenance);
        Assert.True(slot13to14.IsAvailable);
    }

    [Fact]
    public async Task IsAvailableAsync_ReturnsFalse_WhenMaintenanceScheduled()
    {
        var db = Guid.NewGuid().ToString();
        using var context = CreateTestContext(db, TenantA);

        var maintenanceDate = AppClock.TodayLocal.AddDays(7);

        context.CourtMaintenanceSchedules.Add(new CourtMaintenanceSchedule
        {
            OrganizationId = TenantA,
            CourtId = 101,
            StartDate = maintenanceDate,
            EndDate = maintenanceDate,
            StartTime = new TimeSpan(14, 0, 0),
            EndTime = new TimeSpan(16, 0, 0),
            Reason = "Power inspection",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var bookingService = new BookingService(context);

        // Overlapping slot: 14:00 - 15:00
        var isAvailable14 = await bookingService.IsAvailableAsync(101, maintenanceDate, new TimeSpan(14, 0, 0), new TimeSpan(15, 0, 0));
        Assert.False(isAvailable14);

        // Non-overlapping slot: 09:00 - 10:00
        var isAvailable9 = await bookingService.IsAvailableAsync(101, maintenanceDate, new TimeSpan(9, 0, 0), new TimeSpan(10, 0, 0));
        Assert.True(isAvailable9);
    }

    [Fact]
    public async Task MultiTenantIsolation_TenantAScheduleDoesNotAffectTenantB()
    {
        var db = Guid.NewGuid().ToString();

        // Seed as Tenant A
        using (var contextA = CreateTestContext(db, TenantA))
        {
            var testDate = AppClock.TodayLocal.AddDays(4);
            contextA.CourtMaintenanceSchedules.Add(new CourtMaintenanceSchedule
            {
                OrganizationId = TenantA,
                CourtId = 101,
                StartDate = testDate,
                EndDate = testDate,
                Reason = "Tenant A Court Work",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            await contextA.SaveChangesAsync();
        }

        // Query as Tenant B
        using (var contextB = TestDbContextFactory.CreateInMemory(db, TenantB))
        {
            var schedulesB = await contextB.CourtMaintenanceSchedules.ToListAsync();
            // Tenant B must not see Tenant A's maintenance schedule
            Assert.Empty(schedulesB);

            // Tenant B's court slots must be completely unaffected
            var bookingServiceB = new BookingService(contextB);
            var slotsB = await bookingServiceB.GetAvailableSlotsAsync(201, AppClock.TodayLocal.AddDays(4));
            Assert.NotEmpty(slotsB);
            Assert.All(slotsB, s => Assert.False(s.IsMaintenance));
        }
    }

    [Fact]
    public async Task ScheduleMaintenance_DetectsActiveBookingConflicts()
    {
        var db = Guid.NewGuid().ToString();
        using var context = CreateTestContext(db, TenantA);

        var targetDate = AppClock.TodayLocal.AddDays(10);

        // Create an active booking on Court 101 at 10:00 - 11:00
        var booking = new Booking
        {
            OrganizationId = TenantA,
            CourtId = 101,
            CustomerName = "Maria Santos",
            CustomerPhone = "09171234567",
            CustomerEmail = "maria@example.com",
            BookingReference = "PB-CONFLICT-01",
            BookingDate = targetDate,
            StartTime = new TimeSpan(10, 0, 0),
            EndTime = new TimeSpan(11, 0, 0),
            Price = 300m,
            BookingStatus = BookingStatus.Confirmed,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        context.Bookings.Add(booking);
        await context.SaveChangesAsync();

        context.BookingTimeSlots.Add(new BookingTimeSlot
        {
            OrganizationId = TenantA,
            BookingId = booking.Id,
            CourtId = 101,
            TimeSlotId = 10, // 10:00 - 11:00
            BookingDate = targetDate,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        // Create CourtService and TimeSlotService
        var courtService = new CourtService(context);
        var timeSlotService = new TimeSlotService(context);
        var pageModel = new MaintenanceModel(courtService, timeSlotService, context)
        {
            NewSchedule = new MaintenanceModel.ScheduleMaintenanceInput
            {
                CourtId = 101,
                StartDate = targetDate,
                EndDate = targetDate,
                IsAllDay = true,
                Reason = "Roof Repair",
                Force = false
            }
        };

        // Post without force
        var result = await pageModel.OnPostScheduleMaintenanceAsync();

        // Must detect conflict and not save
        Assert.Single(pageModel.Conflicts);
        Assert.Equal("PB-CONFLICT-01", pageModel.Conflicts[0].BookingReference);
        Assert.Contains("Found 1 active customer booking", pageModel.ErrorMessage);

        // Schedule was not added
        var savedSchedules = await context.CourtMaintenanceSchedules.ToListAsync();
        Assert.Empty(savedSchedules);

        // Now post WITH Force = true
        pageModel.NewSchedule.Force = true;
        var forceResult = await pageModel.OnPostScheduleMaintenanceAsync();

        // Should now succeed and add the schedule
        savedSchedules = await context.CourtMaintenanceSchedules.ToListAsync();
        Assert.Single(savedSchedules);
        Assert.Equal("Roof Repair", savedSchedules[0].Reason);
    }
}
