namespace SaludConecta.Integration.Domain.Resources;

/// <summary>FHIR resource types integrated in the MVP (CON17). Names match the FHIR type names.</summary>
public enum ClinicalResourceType
{
    AllergyIntolerance,
    Condition,
    MedicationStatement,
    Observation,
    Encounter,
    DocumentReference
}
