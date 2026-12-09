using Microsoft.EntityFrameworkCore;
using PickleBallBooking.Models;
using PickleBallBooking.Tests.Infrastructure;
using Xunit;

namespace PickleBallBooking.Tests;

/// <summary>
/// Tenant-managed homepage FAQs: proves the DbContext layer isolates FAQ rows per
/// tenant, stamps OrganizationId on insert, rejects writes with no tenant, and that
/// ordering/filtering behave the way the service and UI rely on.
/// </summary>
public class TenantFaqTests
{
    private const int TenantA = 1;
    private const int TenantB = 2;

    [Fact]
    public async Task Faqs_AreIsolatedPerTenant()
    {
        var db = Guid.NewGuid().ToString();

        await using (var a = TestDbContextFactory.CreateInMemory(db, TenantA))
        {
            a.FaqItems.Add(new FaqItem { Question = "A?", Answer = "A." });
            await a.SaveChangesAsync();
        }

        await using (var b = TestDbContextFactory.CreateInMemory(db, TenantB))
        {
            b.FaqItems.Add(new FaqItem { Question = "B?", Answer = "B." });
            await b.SaveChangesAsync();

            // Tenant B must only ever see its own FAQ.
            var visible = await b.FaqItems.ToListAsync();
            Assert.Single(visible);
            Assert.Equal("B?", visible[0].Question);
        }
    }

    [Fact]
    public async Task CrossTenantItem_IsNotVisible()
    {
        var db = Guid.NewGuid().ToString();
        int itemId;

        await using (var a = TestDbContextFactory.CreateInMemory(db, TenantA))
        {
            var item = new FaqItem { Question = "Secret", Answer = "hidden" };
            a.FaqItems.Add(item);
            await a.SaveChangesAsync();
            itemId = item.Id;
        }

        await using (var b = TestDbContextFactory.CreateInMemory(db, TenantB))
        {
            var found = await b.FaqItems.FirstOrDefaultAsync(f => f.Id == itemId);
            Assert.Null(found);
        }
    }

    [Fact]
    public async Task Save_StampsCurrentOrganizationId()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateInMemory(db, TenantA);

        // Deliberately supply a wrong OrganizationId: the tenant write guard must override it.
        var item = new FaqItem { Question = "Q", Answer = "A", OrganizationId = 999 };
        ctx.FaqItems.Add(item);
        await ctx.SaveChangesAsync();

        Assert.Equal(TenantA, item.OrganizationId);
    }

    [Fact]
    public async Task Save_WithoutResolvedTenant_Throws()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateWithoutTenant(db);

        ctx.FaqItems.Add(new FaqItem { Question = "Q", Answer = "A" });

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task InactiveFaqs_AreExcludedFromActiveQuery()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateInMemory(db, TenantA);

        ctx.FaqItems.Add(new FaqItem { Question = "Visible", Answer = "x", IsActive = true });
        ctx.FaqItems.Add(new FaqItem { Question = "Hidden",  Answer = "y", IsActive = false });
        await ctx.SaveChangesAsync();

        var active = await ctx.FaqItems.Where(f => f.IsActive).ToListAsync();

        Assert.Single(active);
        Assert.Equal("Visible", active[0].Question);
    }

    [Fact]
    public async Task Faqs_OrderByDisplayOrder_ThenId()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateInMemory(db, TenantA);

        ctx.FaqItems.Add(new FaqItem { Question = "Third",  Answer = "c", DisplayOrder = 2 });
        ctx.FaqItems.Add(new FaqItem { Question = "First",  Answer = "a", DisplayOrder = 0 });
        ctx.FaqItems.Add(new FaqItem { Question = "Second", Answer = "b", DisplayOrder = 1 });
        await ctx.SaveChangesAsync();

        var ordered = await ctx.FaqItems
            .OrderBy(f => f.DisplayOrder)
            .ThenBy(f => f.Id)
            .Select(f => f.Question)
            .ToListAsync();

        Assert.Equal(new[] { "First", "Second", "Third" }, ordered);
    }

    [Fact]
    public async Task DeletingOrganization_CascadesToFaqs()
    {
        var db = Guid.NewGuid().ToString();
        await using var ctx = TestDbContextFactory.CreateInMemory(db, TenantA);

        var org = new Organization { Name = "Org", Slug = "org" };
        ctx.Organizations.Add(org);
        await ctx.SaveChangesAsync();

        ctx.FaqItems.Add(new FaqItem { Question = "Q", Answer = "A" });
        await ctx.SaveChangesAsync();

        // InMemory enforces the configured relationship/cascade semantics.
        ctx.Organizations.Remove(org);
        await ctx.SaveChangesAsync();

        Assert.Empty(await ctx.FaqItems.ToListAsync());
    }
}
