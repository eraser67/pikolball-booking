using Microsoft.AspNetCore.Mvc.RazorPages;
using PickleBallBooking.Services;

namespace PickleBallBooking.Pages
{
    /// <summary>
    /// Public booking / rescheduling policy for the CURRENT tenant.
    /// Content is managed per-venue from Admin > Org Settings.
    /// </summary>
    public class PolicyModel : PageModel
    {
        private readonly IOrganizationService _organizationService;

        public PolicyModel(IOrganizationService organizationService)
        {
            _organizationService = organizationService;
        }

        public string? PolicyTitle { get; set; }
        public string? PolicyText { get; set; }
        public string? OrgName { get; set; }

        public async Task OnGetAsync()
        {
            var org = await _organizationService.GetCurrentAsync();
            if (org is null) return;

            OrgName     = org.Name;
            PolicyTitle = org.PolicyTitle;
            PolicyText  = org.PolicyText;
        }
    }
}
