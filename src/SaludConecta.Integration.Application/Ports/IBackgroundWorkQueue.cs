namespace SaludConecta.Integration.Application.Ports;

/// <summary>Runs work after the request or message that created it was committed.</summary>
public interface IIntegrationRunQueue
{
    void Enqueue(Guid runId);
}

public interface IIntegrityRepairQueue
{
    void Enqueue(Guid resourceId);
}
