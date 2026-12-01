namespace SaludConecta.Integration.Domain.Sync;

/// <summary>
/// A patient whose information is kept preloaded by the scheduled synchronization while a consent or
/// emergency access is in force. Built only from consumed events; access decisions stay with C&amp;T.
/// </summary>
public sealed class SyncSubscription
{
    private SyncSubscription()
    {
        NetworkId = string.Empty;
    }

    private SyncSubscription(string networkId, Guid patientId, DateTimeOffset validUntil, DateTimeOffset now)
    {
        NetworkId = networkId;
        PatientId = patientId;
        ValidUntil = validUntil;
        UpdatedAt = now;
    }

    public string NetworkId { get; private set; }
    public Guid PatientId { get; private set; }
    public DateTimeOffset ValidUntil { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static SyncSubscription Create(string networkId, Guid patientId, DateTimeOffset validUntil, DateTimeOffset now) =>
        new(networkId, patientId, validUntil, now);

    /// <summary>Keeps the latest end date among every consent or emergency access received.</summary>
    public void Extend(DateTimeOffset validUntil, DateTimeOffset now)
    {
        if (validUntil > ValidUntil)
        {
            ValidUntil = validUntil;
        }

        UpdatedAt = now;
    }

    public bool IsActive(DateTimeOffset now) => ValidUntil > now;
}
