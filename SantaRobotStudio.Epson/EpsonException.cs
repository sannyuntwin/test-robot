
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

    public EpsonException() : this(string.Empty, 0) { }

    public EpsonException(string message) : base(message) { Command = string.Empty; }

    public EpsonException(string message, Exception innerException) : base(message, innerException) { Command = string.Empty; }
}
