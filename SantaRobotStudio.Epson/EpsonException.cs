
namespace SantaRobotStudio.Epson;

public sealed class EpsonException : Exception
{
    public string Command { get; }
    public int ErrorCode { get; }

    public EpsonException(string command, int errorCode)
        : base($"EPSON command {command} failed. Code: {errorCode}")
    {
        Command = command;
        ErrorCode = errorCode;
    }
}
