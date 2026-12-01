namespace SaludConecta.Integration.Application.Events;

/// <summary>Payloads of events/events.md. Only identifiers and metadata, never clinical data.</summary>
public static class IntegrationEventTypes
{
    public const string ResourcesIntegrated = "ResourcesIntegratedEvent";
    public const string SourceUnavailable = "SourceUnavailableEvent";
    public const string IntegrityDiscrepancyDetected = "IntegrityDiscrepancyDetectedEvent";
    public const string DocumentsLinked = "DocumentsLinkedEvent";
    public const string ConsentGranted = "ConsentGrantedEvent";
    public const string EmergencyAccessGranted = "EmergencyAccessGrantedEvent";
}

public sealed record ResourcesIntegratedPayload(Guid PatientId, Guid RunId, string Coverage, IReadOnlyList<ResourceChange> Changes);

public sealed record ResourceChange(Guid ResourceId, string ResourceType, string Change);

public sealed record SourceUnavailablePayload(Guid PatientId, Guid RunId, string SourceId, DateTimeOffset DetectedAt);

public sealed record IntegrityDiscrepancyDetectedPayload(Guid PatientId, Guid ResourceId, string ResourceType, DateTimeOffset DetectedAt);

public sealed record DocumentsLinkedPayload(Guid PatientId, Guid ReferenceDocumentId, Guid CounterReferenceDocumentId);
