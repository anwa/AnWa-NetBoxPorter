namespace AnWa.NetBoxPorter.Cli;

/// <summary>Exit codes of <c>netbox-porter</c>; documented in the README.</summary>
public static class ExitCodes
{
    /// <summary>The command succeeded.</summary>
    public const int Ok = 0;

    /// <summary>Unexpected error (a bug or an unhandled environment problem).</summary>
    public const int UnexpectedError = 1;

    /// <summary>Invalid command line or input: unknown option, invalid value, unknown profile, invalid token format.</summary>
    public const int InvalidUsage = 2;

    /// <summary>NetBox could not be used: no connection, TLS failure, timeout, token rejected or unsupported version.</summary>
    public const int ConnectionFailed = 3;

    /// <summary>The import plan contains errors or unresolved dependencies.</summary>
    public const int PlanHasErrors = 4;

    /// <summary>An import with <c>--apply</c> failed for some objects.</summary>
    public const int ApplyFailed = 5;
}
