namespace SaludConecta.Integration.Domain.Resources;

public enum ResourceIntegrationStatus
{
    /// <summary>Version currently shown in the views.</summary>
    Current,

    /// <summary>Older version, kept as history.</summary>
    Superseded,

    /// <summary>Stored content no longer matches its hash; excluded until it is fetched again from the source.</summary>
    IntegrityFailed
}
