namespace Bloodborne.Formats;

/// <summary>A game file does not have the layout this library supports.</summary>
public sealed class GameFileFormatException : Exception
{
    public GameFileFormatException()
    {
    }

    public GameFileFormatException(string message)
        : base(message)
    {
    }

    public GameFileFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
