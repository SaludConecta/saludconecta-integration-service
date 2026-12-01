namespace SaludConecta.Integration.Domain.Documents;

public enum DocumentContentStatus
{
    /// <summary>Only metadata is stored; content will be fetched when opened.</summary>
    Pending,

    /// <summary>Content stored in object storage with its hash.</summary>
    Stored,

    /// <summary>No cached copy and the source did not respond.</summary>
    Unavailable
}
