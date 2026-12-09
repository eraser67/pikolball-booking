using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PickleBallBooking.Data;
using PickleBallBooking.Models;

namespace PickleBallBooking.Services;

/// <summary>
/// Result of attempting to create an organization (with its initial owner).
/// </summary>
public sealed class CreateOrganizationResult
{
    public bool Success { get; init; }

    /// <summary>A single field-keyed validation message (e.g. "Slug" -> "...").</summary>
    public IReadOnlyDictionary<string, string> Errors { get; init; } = new Dictionary<string, string>();

    /// <summary>The created organization, when <see cref="Success"/> is true.</summary>
    public Organization? Organization { get; init; }

    /// <summary>
    /// True when a NEW Identity user was created for the owner (and therefore needs
    /// to activate their account / set a password). False when an existing user was
    /// reused.
    /// </summary>
    public bool OwnerAccountCreated { get; init; }

    /// <summary>
    /// The Identity user id of the owner (whether newly created or reused). Used by the
    /// caller to build the activation link for a newly created owner.
    /// </summary>
    public string? OwnerUserId { get; init; }

    /// <summary>
    /// A one-time account activation token for a newly created owner, or <c>null</c>
    /// when an existing user was reused. The caller (platform admin UI) turns this into
    /// an activation link. It is never a password and is not stored in plaintext.
    /// </summary>
    public string? OwnerActivationToken { get; init; }
}

/// <summary>
/// Organization/tenant administration operations (Phase 23).
///
/// IMPORTANT - tenancy:
///  - <see cref="Organization"/> and <see cref="OrganizationMember"/> are global (NOT
///    tenant-filtered), because a user must be able to read their own memberships and
///    the platform admin must manage all organizations.
///  - Platform-scoped operations (create org, list all, set status) are only invoked
///    from pages protected by the platform-admin authorization policy.
///  - Tenant-scoped operations (update name, list members) take the CURRENT tenant id
///    from <see cref="ITenantContext"/> - never from client input - so a tenant can
///    only ever act on the organization the hostname resolved to.
/// </summary>
public interface IOrganizationService
{
    /// <summary>
    /// Creates an organization and its initial owner as ONE logical operation:
    /// Organization -> OrganizationMember (OrganizationOwner) -> IdentityUser.
    ///
    /// If the owner email already belongs to an Identity user, that user is REUSED
    /// (no duplicate account) and only the new organization membership is added. Other
    /// memberships are left untouched.
    /// </summary>
    Task<CreateOrganizationResult> CreateAsync(
        string name,
        string slug,
        string ownerName,
        string ownerEmail,
        CancellationToken cancellationToken = default);

    /// <summary>All organizations (platform view) with their owner(s), newest first.</summary>
    Task<List<OrganizationSummary>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>A single organization with owners (platform view), or null.</summary>
    Task<OrganizationSummary?> GetByIdAsync(int organizationId, CancellationToken cancellationToken = default);

    /// <summary>Sets an organization's status (platform admin only).</summary>
    Task<bool> SetStatusAsync(int organizationId, OrganizationStatus status, CancellationToken cancellationToken = default);

    /// <summary>The current tenant organization (from <see cref="ITenantContext"/>), or null.</summary>
    Task<Organization?> GetCurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>Renames the CURRENT tenant organization. Slug/status are not editable here.</summary>
    Task<bool> RenameCurrentAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the CURRENT tenant organization's public location fields
    /// (address, latitude, longitude). Any field may be null to clear it.
    /// </summary>
    Task<bool> UpdateLocationAsync(
        string? address,
        double? latitude,
        double? longitude,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the notification email address for the CURRENT tenant organization.
    /// Null or empty clears the field (disabling org notifications).
    /// </summary>
    Task<bool> UpdateNotificationEmailAsync(string? email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the Telegram chat/group ID for staff alerts for the CURRENT tenant organization.
    /// Null or empty clears the field (disabling org Telegram notifications).
    /// </summary>
    Task<bool> UpdateTelegramChatIdAsync(string? chatId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the custom brand logo storage path for the CURRENT tenant organization.
    /// Null or empty clears the field (reverting to default logo).
    /// </summary>
    Task<bool> UpdateCurrentLogoAsync(string? logoPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the hero image storage path for the CURRENT tenant organization.
    /// Null or empty clears the field (reverting to the default static hero image).
    /// </summary>
    Task<bool> UpdateCurrentHeroImageAsync(string? heroImagePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the hero image storage path for any organization by ID (platform admin only).
    /// Null or empty clears the field.
    /// </summary>
    Task<bool> UpdateHeroImageForOrgAsync(int organizationId, string? heroImagePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates all custom homepage branding fields for the CURRENT tenant organization.
    /// </summary>
    Task<bool> UpdateBrandingAsync(
        string? tagline,
        string? aboutText,
        string? primaryColorHex,
        string? facebookUrl,
        string? instagramUrl,
        string? twitterUrl,
        bool showActivitiesOnHome,
        bool showHowItWorksSection,
        bool showWhyUsSection,
        bool showFaqSection,
        bool showLocationSection,
        IEnumerable<string>? amenityKeys,
        bool showAmenitiesSection,
        string? openingHours,
        string? announcementText,
        bool showAnnouncementBanner,
        CancellationToken cancellationToken = default);

    /// <summary>Members of the CURRENT tenant organization (with their Identity info).</summary>
    Task<List<OrganizationMemberView>> GetCurrentMembersAsync(CancellationToken cancellationToken = default);

    // ── Platform-scoped (cross-tenant) member management ────────────────────

    /// <summary>All members of any org by ID (platform admin only).</summary>
    Task<List<OrganizationMemberView>> GetMembersOfOrgAsync(int organizationId, CancellationToken ct = default);

    /// <summary>
    /// Adds a user to any org by email (platform admin only). If the user doesn't
    /// exist in Identity, returns (false, "User not found."). If already a member,
    /// returns (false, "Already a member.").
    /// </summary>
    Task<(bool Success, string? Error)> AddMemberToOrgAsync(int organizationId, string email, OrganizationRole role, CancellationToken ct = default);

    /// <summary>Removes a member from any org (platform admin only).</summary>
    Task<bool> RemoveMemberFromOrgAsync(int organizationId, string userId, CancellationToken ct = default);

    /// <summary>Changes a member's role in any org (platform admin only).</summary>
    Task<bool> UpdateMemberRoleInOrgAsync(int organizationId, string userId, OrganizationRole newRole, CancellationToken ct = default);

    /// <summary>
    /// Enables or disables the AI payment verification agent for the CURRENT tenant organization.
    /// </summary>
    Task<bool> UpdateAiPaymentVerificationAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the booking policy (title + body) for the CURRENT tenant organization.
    /// Null or empty clears the policy. Returns false when no tenant is resolved
    /// or the title/body exceed the column limits.
    /// </summary>
    Task<bool> UpdateCurrentPolicyAsync(string? title, string? text, CancellationToken cancellationToken = default);

    Task<List<FaqItem>> GetCurrentFaqsAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<FaqItem?> AddCurrentFaqAsync(string question, string answer, CancellationToken cancellationToken = default);
    Task<bool> UpdateCurrentFaqAsync(int id, string question, string answer, bool isActive, CancellationToken cancellationToken = default);
    Task<bool> DeleteCurrentFaqAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> MoveCurrentFaqAsync(int id, bool moveUp, CancellationToken cancellationToken = default);
}


/// <summary>Platform view of an organization.</summary>
public sealed record OrganizationSummary(
    int Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    DateTime CreatedAt,
    IReadOnlyList<OrganizationOwnerView> Owners,
    string? LogoPath = null,
    string? HeroImagePath = null);

/// <summary>An owner/member of an organization joined with Identity account info.</summary>
public sealed record OrganizationOwnerView(
    string UserId,
    string? Email,
    OrganizationRole Role,
    DateTime CreatedAt);

/// <summary>A member row for the tenant "Users" page.</summary>
public sealed record OrganizationMemberView(
    string UserId,
    string? Email,
    OrganizationRole Role,
    DateTime CreatedAt);

/// <inheritdoc />
public sealed class OrganizationService : IOrganizationService
{
    private readonly ApplicationDbContext _context;
    private readonly UserManager<IdentityUser> _userManager;
    private readonly ITenantContext _tenantContext;
    private readonly IReservedSlugs _reservedSlugs;

    public OrganizationService(
        ApplicationDbContext context,
        UserManager<IdentityUser> userManager,
        ITenantContext tenantContext,
        IReservedSlugs reservedSlugs)
    {
        _context = context;
        _userManager = userManager;
        _tenantContext = tenantContext;
        _reservedSlugs = reservedSlugs;
    }

    public async Task<CreateOrganizationResult> CreateAsync(
        string name,
        string slug,
        string ownerName,
        string ownerEmail,
        CancellationToken cancellationToken = default)
    {
        // Normalize the same way hostname resolution and Identity do.
        var trimmedName = (name ?? string.Empty).Trim();
        var normalizedSlug = (slug ?? string.Empty).Trim().ToLowerInvariant();
        var normalizedEmail = (ownerEmail ?? string.Empty).Trim();

        var errors = await ValidateAsync(trimmedName, normalizedSlug, normalizedEmail, cancellationToken);
        if (errors.Count > 0)
        {
            return new CreateOrganizationResult { Success = false, Errors = errors };
        }

        // Reuse an existing Identity user when the email is already registered; never
        // create a duplicate. Existing memberships are preserved.
        var owner = await _userManager.FindByEmailAsync(normalizedEmail);
        var ownerAccountCreated = false;
        string? activationToken = null;

        if (owner is null)
        {
            owner = new IdentityUser
            {
                UserName = normalizedEmail,
                Email = normalizedEmail,
                // Not confirmed: the owner must activate and set their own password.
                EmailConfirmed = false
            };

            // No password is set here - the owner establishes credentials through the
            // activation flow. This keeps a permanent password out of the admin UI.
            var createResult = await _userManager.CreateAsync(owner);
            if (!createResult.Succeeded)
            {
                return new CreateOrganizationResult
                {
                    Success = false,
                    Errors = new Dictionary<string, string>
                    {
                        ["OwnerEmail"] = string.Join(" ", createResult.Errors.Select(e => e.Description))
                    }
                };
            }

            ownerAccountCreated = true;
            activationToken = await _userManager.GenerateEmailConfirmationTokenAsync(owner);
        }

        var now = DateTime.UtcNow;
        var organization = new Organization
        {
            Name = trimmedName,
            Slug = normalizedSlug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
            UpdatedAt = now
        };

        // Organization + its initial owner membership are ONE logical operation.
        // Npgsql's NpgsqlRetryingExecutionStrategy (EnableRetryOnFailure) forbids
        // user-initiated transactions unless they run inside CreateExecutionStrategy().
        var strategy = _context.Database.CreateExecutionStrategy();
        var transactionResult = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                _context.Organizations.Add(organization);
                await _context.SaveChangesAsync(cancellationToken);

                _context.OrganizationMembers.Add(new OrganizationMember
                {
                    OrganizationId = organization.Id,
                    UserId = owner.Id,
                    Role = OrganizationRole.OrganizationOwner,
                    CreatedAt = now
                });

                // Auto-assign default Free / Trial subscription plan so new org has immediate access
                var defaultPlan = await _context.SubscriptionPlans
                    .FirstOrDefaultAsync(p => p.IsFree && p.IsActive, cancellationToken)
                    ?? await _context.SubscriptionPlans.FirstOrDefaultAsync(p => p.IsActive, cancellationToken);

                if (defaultPlan is not null)
                {
                    _context.Subscriptions.Add(new Subscription
                    {
                        OrganizationId = organization.Id,
                        PlanId         = defaultPlan.Id,
                        Status         = SubscriptionStatus.Trial,
                        TrialEndDate   = DateOnly.FromDateTime(now.AddDays(30)),
                        Notes          = "Auto-assigned trial on organization creation.",
                        CreatedAt      = now,
                        UpdatedAt      = now
                    });
                }

                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException)
            {
                // Safety net for a concurrent insert of the same slug.
                await transaction.RollbackAsync(cancellationToken);
                _context.ChangeTracker.Clear();
                return false;
            }
        });

        if (!transactionResult)
        {
            return new CreateOrganizationResult
            {
                Success = false,
                Errors = new Dictionary<string, string>
                {
                    ["Slug"] = "That subdomain is already taken."
                }
            };
        }

        return new CreateOrganizationResult
        {
            Success = true,
            Organization = organization,
            OwnerUserId = owner.Id,
            OwnerAccountCreated = ownerAccountCreated,
            OwnerActivationToken = activationToken
        };
    }

    private async Task<Dictionary<string, string>> ValidateAsync(
        string name,
        string slug,
        string email,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();

        // Organization name
        if (string.IsNullOrWhiteSpace(name))
        {
            errors["Name"] = "Organization name is required.";
        }
        else if (name.Length > 150)
        {
            errors["Name"] = "Organization name must be 150 characters or fewer.";
        }

        // Slug: same rules as hostname resolution (Phase 22).
        if (string.IsNullOrWhiteSpace(slug))
        {
            errors["Slug"] = "Subdomain is required.";
        }
        else if (slug.Length > 63 || !TenantHostParser.IsValidSlugLabel(slug))
        {
            errors["Slug"] = "Subdomain must be a single DNS label (letters, numbers, hyphens; no dots, spaces or symbols).";
        }
        else if (_reservedSlugs.IsReserved(slug))
        {
            errors["Slug"] = "That subdomain is reserved and cannot be used.";
        }
        else if (await _context.Organizations.AnyAsync(o => o.Slug == slug, cancellationToken))
        {
            errors["Slug"] = "That subdomain is already taken.";
        }

        // Owner email: required + a valid format (matches Identity expectations).
        if (string.IsNullOrWhiteSpace(email))
        {
            errors["OwnerEmail"] = "Owner email is required.";
        }
        else if (!IsValidEmail(email))
        {
            errors["OwnerEmail"] = "Enter a valid email address.";
        }

        return errors;
    }

    /// <summary>
    /// Lightweight email-format check mirroring ASP.NET Core Identity's expectations
    /// (a non-empty local part, an "@", and a domain containing a dot). We avoid adding
    /// a new dependency; the attribute-level check in the page provides the same UX.
    /// </summary>
    private static bool IsValidEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0 || at != email.LastIndexOf('@') || at == email.Length - 1)
        {
            return false;
        }

        var domain = email[(at + 1)..];
        if (domain.Length == 0 || domain.Contains(' ') || email.Contains(' '))
        {
            return false;
        }

        var dot = domain.IndexOf('.');
        return dot > 0 && dot < domain.Length - 1;
    }

    public async Task<List<OrganizationSummary>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var organizations = await _context.Organizations
            .AsNoTracking()
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);

        return await BuildSummariesAsync(organizations, cancellationToken);
    }

    public async Task<OrganizationSummary?> GetByIdAsync(int organizationId, CancellationToken cancellationToken = default)
    {
        var organization = await _context.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return null;
        }

        var summaries = await BuildSummariesAsync(new List<Organization> { organization }, cancellationToken);
        return summaries.Single();
    }

    private async Task<List<OrganizationSummary>> BuildSummariesAsync(
        List<Organization> organizations,
        CancellationToken cancellationToken)
    {
        if (organizations.Count == 0)
        {
            return new List<OrganizationSummary>();
        }

        var ids = organizations.Select(o => o.Id).ToList();

        var memberships = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(m => ids.Contains(m.OrganizationId))
            .ToListAsync(cancellationToken);

        var userIds = memberships.Select(m => m.UserId).Distinct().ToList();
        var users = await _context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);

        return organizations
            .Select(o => new OrganizationSummary(
                o.Id,
                o.Name,
                o.Slug,
                o.Status,
                o.CreatedAt,
                memberships
                    .Where(m => m.OrganizationId == o.Id)
                    .OrderBy(m => m.Role)
                    .ThenBy(m => m.CreatedAt)
                    .Select(m => new OrganizationOwnerView(
                        m.UserId,
                        users.TryGetValue(m.UserId, out var email) ? email : null,
                        m.Role,
                        m.CreatedAt))
                    .ToList(),
                o.LogoPath,
                o.HeroImagePath))
            .ToList();
    }

    public async Task<bool> SetStatusAsync(
        int organizationId,
        OrganizationStatus status,
        CancellationToken cancellationToken = default)
    {
        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return false;
        }

        organization.Status = status;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Organization?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        // The tenant comes from ITenantContext (hostname-resolved), never client input.
        var id = _tenantContext.OrganizationId;
        if (id is null)
        {
            return null;
        }

        return await _context.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);
    }

    public async Task<bool> RenameCurrentAsync(string name, CancellationToken cancellationToken = default)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 150)
        {
            return false;
        }

        var id = _tenantContext.OrganizationId;
        if (id is null)
        {
            return false;
        }

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null)
        {
            return false;
        }

        organization.Name = trimmed;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateLocationAsync(
        string? address,
        double? latitude,
        double? longitude,
        CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null) return false;

        organization.Address   = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        organization.Latitude  = latitude;
        organization.Longitude = longitude;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateNotificationEmailAsync(string? email, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null) return false;

        var trimmed = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        organization.NotificationEmail = trimmed;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateTelegramChatIdAsync(string? chatId, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null) return false;

        var trimmed = string.IsNullOrWhiteSpace(chatId) ? null : chatId.Trim();
        organization.TelegramChatId = trimmed;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateAiPaymentVerificationAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null) return false;

        organization.EnableAiPaymentVerification = enabled;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateCurrentLogoAsync(string? logoPath, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null) return false;

        organization.LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath.Trim();
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateCurrentHeroImageAsync(string? heroImagePath, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);

        if (organization is null) return false;

        organization.HeroImagePath = string.IsNullOrWhiteSpace(heroImagePath) ? null : heroImagePath.Trim();
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateHeroImageForOrgAsync(int organizationId, string? heroImagePath, CancellationToken cancellationToken = default)
    {
        // Platform-admin cross-tenant operation: load without tenant filter.
        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null) return false;

        organization.HeroImagePath = string.IsNullOrWhiteSpace(heroImagePath) ? null : heroImagePath.Trim();
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdateBrandingAsync(
        string? tagline,
        string? aboutText,
        string? primaryColorHex,
        string? facebookUrl,
        string? instagramUrl,
        string? twitterUrl,
        bool showActivitiesOnHome,
        bool showHowItWorksSection,
        bool showWhyUsSection,
        bool showFaqSection,
        bool showLocationSection,
        IEnumerable<string>? amenityKeys,
        bool showAmenitiesSection,
        string? openingHours,
        string? announcementText,
        bool showAnnouncementBanner,
        CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);
        if (organization is null) return false;

        // Sanitize color: must be #RRGGBB or null.
        var color = primaryColorHex?.Trim();
        if (!string.IsNullOrEmpty(color) && !System.Text.RegularExpressions.Regex.IsMatch(color, @"^#[0-9A-Fa-f]{6}$"))
            color = null;

        organization.Tagline                = string.IsNullOrWhiteSpace(tagline)         ? null : tagline.Trim();
        organization.AboutText              = string.IsNullOrWhiteSpace(aboutText)       ? null : aboutText.Trim();
        organization.PrimaryColorHex        = color;
        organization.FacebookUrl            = string.IsNullOrWhiteSpace(facebookUrl)     ? null : facebookUrl.Trim();
        organization.InstagramUrl           = string.IsNullOrWhiteSpace(instagramUrl)    ? null : instagramUrl.Trim();
        organization.TwitterUrl             = string.IsNullOrWhiteSpace(twitterUrl)      ? null : twitterUrl.Trim();
        organization.ShowActivitiesOnHome   = showActivitiesOnHome;
        organization.ShowHowItWorksSection  = showHowItWorksSection;
        organization.ShowWhyUsSection       = showWhyUsSection;
        organization.ShowFaqSection         = showFaqSection;
        organization.ShowLocationSection    = showLocationSection;
        organization.AmenitiesKeys          = Models.VenueAmenities.Serialize(amenityKeys);
        organization.ShowAmenitiesSection   = showAmenitiesSection;
        organization.OpeningHours           = string.IsNullOrWhiteSpace(openingHours)    ? null : openingHours.Trim();
        organization.AnnouncementText       = string.IsNullOrWhiteSpace(announcementText)? null : announcementText.Trim();
        organization.ShowAnnouncementBanner = showAnnouncementBanner;
        organization.UpdatedAt              = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<List<OrganizationMemberView>> GetCurrentMembersAsync(CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null)
        {
            return new List<OrganizationMemberView>();
        }

        var memberships = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(m => m.OrganizationId == id.Value)
            .OrderBy(m => m.Role)
            .ThenBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        var userIds = memberships.Select(m => m.UserId).Distinct().ToList();
        var users = await _context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);

        return memberships
            .Select(m => new OrganizationMemberView(
                m.UserId,
                users.TryGetValue(m.UserId, out var email) ? email : null,
                m.Role,
                m.CreatedAt))
            .ToList();
    }

    // ── Platform-scoped (cross-tenant) member management ────────────────────

    public async Task<List<OrganizationMemberView>> GetMembersOfOrgAsync(int organizationId, CancellationToken ct = default)
    {
        var memberships = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId)
            .OrderBy(m => m.Role)
            .ThenBy(m => m.CreatedAt)
            .ToListAsync(ct);

        var userIds = memberships.Select(m => m.UserId).Distinct().ToList();
        var users = await _context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

        return memberships
            .Select(m => new OrganizationMemberView(
                m.UserId,
                users.TryGetValue(m.UserId, out var email) ? email : null,
                m.Role,
                m.CreatedAt))
            .ToList();
    }

    public async Task<(bool Success, string? Error)> AddMemberToOrgAsync(
        int organizationId, string email, OrganizationRole role, CancellationToken ct = default)
    {
        var user = await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == email.Trim(), ct);

        if (user is null)
            return (false, "No account found with that email address.");

        var existing = await _context.OrganizationMembers
            .AnyAsync(m => m.OrganizationId == organizationId && m.UserId == user.Id, ct);

        if (existing)
            return (false, "This user is already a member of the organization.");

        _context.OrganizationMembers.Add(new OrganizationMember
        {
            OrganizationId = organizationId,
            UserId         = user.Id,
            Role           = role,
            CreatedAt      = DateTime.UtcNow
        });

        await _context.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<bool> RemoveMemberFromOrgAsync(int organizationId, string userId, CancellationToken ct = default)
    {
        var member = await _context.OrganizationMembers
            .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId, ct);

        if (member is null) return false;

        _context.OrganizationMembers.Remove(member);
        await _context.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateMemberRoleInOrgAsync(
        int organizationId, string userId, OrganizationRole newRole, CancellationToken ct = default)
    {
        var member = await _context.OrganizationMembers
            .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId, ct);

        if (member is null) return false;

                member.Role = newRole;
        await _context.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateCurrentPolicyAsync(string? title, string? text, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return false;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == id.Value, cancellationToken);
        if (organization is null) return false;

        var cleanTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        var cleanText  = string.IsNullOrWhiteSpace(text)  ? null : text.Trim();

        if (cleanTitle is { Length: > 200 }) return false;
        if (cleanText  is { Length: > 8000 }) return false;

        organization.PolicyTitle = cleanTitle;
        organization.PolicyText  = cleanText;
        organization.UpdatedAt   = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<List<FaqItem>> GetCurrentFaqsAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return new List<FaqItem>();

        var query = _context.FaqItems.AsNoTracking().Where(f => f.OrganizationId == id.Value);
        if (!includeInactive) query = query.Where(f => f.IsActive);

        return await query.OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToListAsync(cancellationToken);
    }

    public async Task<FaqItem?> AddCurrentFaqAsync(string question, string answer, CancellationToken cancellationToken = default)
    {
        var id = _tenantContext.OrganizationId;
        if (id is null) return null;
        if (!TryNormalizeFaqInput(question, answer, out var q, out var a)) return null;

        var maxOrder = await _context.FaqItems
            .Where(f => f.OrganizationId == id.Value)
            .Select(f => (int?)f.DisplayOrder)
            .MaxAsync(cancellationToken) ?? -1;

        var now = DateTime.UtcNow;
        var item = new FaqItem
        {
            OrganizationId = id.Value,
            Question = q,
            Answer = a,
            DisplayOrder = maxOrder + 1,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.FaqItems.Add(item);
        await _context.SaveChangesAsync(cancellationToken);
        return item;
    }

    public async Task<bool> UpdateCurrentFaqAsync(int id, string question, string answer, bool isActive, CancellationToken cancellationToken = default)
    {
        var orgId = _tenantContext.OrganizationId;
        if (orgId is null) return false;
        if (!TryNormalizeFaqInput(question, answer, out var q, out var a)) return false;

        var item = await _context.FaqItems
            .FirstOrDefaultAsync(f => f.Id == id && f.OrganizationId == orgId.Value, cancellationToken);
        if (item is null) return false;

        item.Question = q;
        item.Answer = a;
        item.IsActive = isActive;
        item.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteCurrentFaqAsync(int id, CancellationToken cancellationToken = default)
    {
        var orgId = _tenantContext.OrganizationId;
        if (orgId is null) return false;

        var item = await _context.FaqItems
            .FirstOrDefaultAsync(f => f.Id == id && f.OrganizationId == orgId.Value, cancellationToken);
        if (item is null) return false;

        _context.FaqItems.Remove(item);
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> MoveCurrentFaqAsync(int id, bool moveUp, CancellationToken cancellationToken = default)
    {
        var orgId = _tenantContext.OrganizationId;
        if (orgId is null) return false;

        var items = await _context.FaqItems
            .Where(f => f.OrganizationId == orgId.Value)
            .OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

        var index = items.FindIndex(f => f.Id == id);
        if (index < 0) return false;

        var target = moveUp ? index - 1 : index + 1;
        if (target < 0 || target >= items.Count) return false;

        var current = items[index];
        var neighbour = items[target];
        var now = DateTime.UtcNow;

        (current.DisplayOrder, neighbour.DisplayOrder) = (neighbour.DisplayOrder, current.DisplayOrder);
        current.UpdatedAt = now;
        neighbour.UpdatedAt = now;

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static bool TryNormalizeFaqInput(string? question, string? answer, out string q, out string a)
    {
        q = (question ?? string.Empty).Trim();
        a = (answer ?? string.Empty).Trim();
        return q.Length is > 0 and <= 200 && a.Length is > 0 and <= 1000;
    }
}
