namespace MedReach.Field.Services;

/// <summary>
/// A tablet can be on Wi-Fi while the server is off or out of reach. That is treated like being offline:
/// work carries on from what is saved here and nothing is reported as an error.
/// </summary>
public static class ServerReach
{
    public const string Message = "The server can't be reached right now. Your work is saved on this tablet and will sync when it is back.";

    /// <summary>No answer at all, a timeout, or a server that is up but failing.</summary>
    public static bool IsUnreachable(Exception ex)
        => ex is TaskCanceledException
           || ex is HttpRequestException { StatusCode: null or >= System.Net.HttpStatusCode.InternalServerError };
}
