using System.Security.Claims;

namespace HarvestBridge.Presentation.Authorization
{
    public static class ClaimsPrincipalExtensions
    {
        // Logged-in user's ID from the authentication ticket.
        public static int GetUserId(this ClaimsPrincipal user)
        {
            return int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        }
    }
}