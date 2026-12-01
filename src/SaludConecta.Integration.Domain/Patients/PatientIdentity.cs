namespace SaludConecta.Integration.Domain.Patients;

/// <summary>A patient's identity document, used to match <c>Patient.identifier</c> at the sources (TS006).</summary>
public sealed record PatientIdentity
{
    public const string DniSystem = "urn:pe:dni";
    public const string CeSystem = "urn:pe:ce";

    public PatientIdentity(Guid patientId, DocumentType documentType, string documentNumber)
    {
        if (patientId == Guid.Empty)
        {
            throw new ArgumentException("Patient id is required.", nameof(patientId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(documentNumber);
        PatientId = patientId;
        DocumentType = documentType;
        DocumentNumber = documentNumber.Trim();
    }

    public Guid PatientId { get; }
    public DocumentType DocumentType { get; }
    public string DocumentNumber { get; }

    /// <summary>FHIR identifier system for the document type, or null when the MVP has none (passport).</summary>
    public string? IdentifierSystem => DocumentType switch
    {
        DocumentType.Dni => DniSystem,
        DocumentType.Ce => CeSystem,
        _ => null
    };

    /// <summary>True when some identifier has the same document type (system) and number.</summary>
    public bool Matches(IEnumerable<PatientIdentifier> identifiers)
    {
        var system = IdentifierSystem;
        return system is not null && identifiers.Any(identifier =>
            string.Equals(identifier.System, system, StringComparison.Ordinal) &&
            string.Equals(identifier.Value?.Trim(), DocumentNumber, StringComparison.Ordinal));
    }
}

public sealed record PatientIdentifier(string? System, string? Value);
