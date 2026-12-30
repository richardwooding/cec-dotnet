namespace CecPlayback;

/// <summary>A CEC adapter operation failed.</summary>
public class CecException : IOException
{
    /// <summary>Creates an exception.</summary>
    public CecException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public CecException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    public CecException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an exception for a failed system call.</summary>
    /// <param name="message">What failed, including the system error text.</param>
    /// <param name="errno">The Linux error number.</param>
    public CecException(string message, int errno)
        : base(message) => Errno = errno;

    /// <summary>The Linux error number (errno), or 0 if the failure was not a system call.</summary>
    public int Errno { get; }
}
