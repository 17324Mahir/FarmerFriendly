namespace HarvestBridge.Presentation.Authorization
{
    // Role names used in [Authorize(Roles = ...)]
    public static class AppRoles
    {
        public const string Buyer = "Buyer";
        public const string Coordinator = "Coordinator";
        public const string BuyerOrCoordinator = "Buyer,Coordinator";
    }
}