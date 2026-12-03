namespace IpConfig.Models;

public sealed record CommandResult(bool Success, string Message)
{
    public static CommandResult Ok() => new(true, "");
    public static CommandResult Fail(string message) => new(false, message);
}
