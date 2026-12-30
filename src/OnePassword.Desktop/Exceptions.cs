using System;

namespace OnePassword.Desktop;

/// <summary>1Password reported an error.</summary>
public class OnePasswordException : Exception
{
    /// <summary>Creates the exception.</summary>
    public OnePasswordException(string message, string? errorName = null) : base(message) => ErrorName = errorName;

    /// <summary>The name of the error, such as RateLimitExceeded, or null if 1Password gave none.</summary>
    public string? ErrorName { get; }
}

/// <summary>The desktop app cannot be reached. It is missing, not running, or does not allow the connection.</summary>
public sealed class DesktopAppException : OnePasswordException
{
    /// <summary>Creates the exception.</summary>
    public DesktopAppException(string message, int returnCode = 0) : base(message) => ReturnCode = returnCode;

    /// <summary>The code from the library of the app, or 0 if the library was not loaded.</summary>
    public int ReturnCode { get; }
}
