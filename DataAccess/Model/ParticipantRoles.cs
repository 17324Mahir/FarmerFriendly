namespace HarvestBridge.DAL.Model;

public static class ParticipantRoles
{
    public const string Farmer = "Farmer";
    public const string Buyer = "Buyer";
    public const string Coordinator = "Coordinator";
    public const string TransportOperator = "TransportOperator";
    public const string StorageOperator = "StorageOperator";
    public const string Driver = "Driver";
    public const string Admin = "Admin";

    public static IReadOnlyList<string> All { get; } =
        [Farmer, Buyer, Coordinator, TransportOperator, StorageOperator, Driver, Admin];

    public static bool IsPublic(string? role) => role is Farmer or Buyer;
}
