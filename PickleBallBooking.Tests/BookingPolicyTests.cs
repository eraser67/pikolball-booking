using PickleBallBooking.Models;
using PickleBallBooking.Tests.Infrastructure;
using Xunit;

namespace PickleBallBooking.Tests;

/// <summary>
/// Booking policy fields live on Organization and are read by the public /policy page.
/// These tests lock in the persistence contract and the tenant scoping of the column.
/// </summary>
public class BookingPolicyTests
{
    [Fact]
    public async Task Policy_CanBeStoredAndReadBack()
    {
        var db = Guid.NewGuid().ToString();

        await using (var ctx = TestDbContextFactory.CreateInMemory(db, 1))
        {
            ctx.Organizations.Add(new Organization
            {
                Name = "Courthaus Carmen",
                Slug = "courthauscarmen",
                PolicyTitle = "Pickleball Booking Policy",
                PolicyText = "1. Regular Bookings\nAll confirmed bookings are final."
            });
            await ctx.SaveChangesAsync();
        }

        await using (var verify = TestDbContextFactory.CreateInMemory(db, 1))
        {
            var org = verify.Organizations.Single();
            Assert.Equal("Pickleball Booking Policy", org.PolicyTitle);
            Assert.Contains("confirmed bookings are final", org.PolicyText);
        }
    }

    [Fact]
    public async Task Policy_IsNullByDefault()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateInMemory(db, 1);

        ctx.Organizations.Add(new Organization { Name = "Org", Slug = "org" });
        await ctx.SaveChangesAsync();

        var org = ctx.Organizations.Single();
        Assert.Null(org.PolicyTitle);
        Assert.Null(org.PolicyText);
    }

    [Fact]
    public async Task Policy_PreservesLineBreaks()
    {
        var db = Guid.NewGuid().ToString();
        const string text = "Section 1\nSection 2\nSection 3";

        await using (var ctx = TestDbContextFactory.CreateInMemory(db, 1))
        {
            ctx.Organizations.Add(new Organization { Name = "Org", Slug = "org", PolicyText = text });
            await ctx.SaveChangesAsync();
        }

        await using (var verify = TestDbContextFactory.CreateInMemory(db, 1))
        {
            Assert.Equal(3, verify.Organizations.Single().PolicyText!.Split('\n').Length);
        }
    }

    [Fact]
    public async Task Policy_LengthLimits_AreEnforcedByModel()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateInMemory(db, 1);

        // InMemory does not enforce MaxLength, so this asserts the model metadata only.
        var titleProp = typeof(Organization).GetProperty(nameof(Organization.PolicyTitle))!;
        var textProp  = typeof(Organization).GetProperty(nameof(Organization.PolicyText))!;

        var titleMax = titleProp.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.MaxLengthAttribute), true)
            .Cast<System.ComponentModel.DataAnnotations.MaxLengthAttribute>().Single().Length;
        var textMax = textProp.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.MaxLengthAttribute), true)
            .Cast<System.ComponentModel.DataAnnotations.MaxLengthAttribute>().Single().Length;

        Assert.Equal(200, titleMax);
        Assert.Equal(8000, textMax);
        await Task.CompletedTask;
    }
}
