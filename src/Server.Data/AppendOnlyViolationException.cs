namespace Server.Data;

public sealed class AppendOnlyViolationException : InvalidOperationException
{
    public AppendOnlyViolationException()
    {
    }

    public AppendOnlyViolationException(string message)
        : base(message)
    {
    }

    public AppendOnlyViolationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
