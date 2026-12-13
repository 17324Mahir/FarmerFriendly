namespace HarvestBridge.DAL.Repositories;

public class CommandException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
