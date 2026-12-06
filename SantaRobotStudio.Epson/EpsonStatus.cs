using System.Globalization;

namespace SantaRobotStudio.Epson;

public sealed class EpsonStatus
{
    public bool Test { get; init; }
    public bool Teach { get; init; }
    public bool Auto { get; init; }
    public bool Warning { get; init; }
    public bool SeriousError { get; init; }
    public bool Safeguard { get; init; }
    public bool EStop { get; init; }
    public bool Error { get; init; }
    public bool Paused { get; init; }
    public bool Running { get; init; }
    public bool Ready { get; init; }

    public int ErrorCode { get; init; }

    public static EpsonStatus Parse(string response)
    {
        string[] parts = response.Trim().Split(',');

        if (parts.Length != 3 ||
            !parts[0].Equals("#GetStatus",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException(
                $"Invalid status response: {response}");
        }

        string bits = parts[1];

        if (bits.Length != 11 ||
            bits.Any(c => c != '0' && c != '1'))
        {
            throw new FormatException(
                "Invalid controller status bits");
        }

        return new EpsonStatus
        {
            Test         = bits[0] == '1',
            Teach        = bits[1] == '1',
            Auto         = bits[2] == '1',
            Warning      = bits[3] == '1',
            SeriousError = bits[4] == '1',
            Safeguard    = bits[5] == '1',
            EStop        = bits[6] == '1',
            Error        = bits[7] == '1',
            Paused       = bits[8] == '1',
            Running      = bits[9] == '1',
            Ready        = bits[10] == '1',

            ErrorCode = int.Parse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture)
        };
    }
}
