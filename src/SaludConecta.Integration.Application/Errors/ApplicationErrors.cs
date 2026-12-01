namespace SaludConecta.Integration.Application.Errors;

/// <summary>Base of the errors the API translates into ProblemDetails. Messages never include clinical data.</summary>
public abstract class ApplicationErrorException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class ResourceNotFoundException(string message) : ApplicationErrorException("NOT_FOUND", message);

public sealed class AccessDeniedException(string code, string message) : ApplicationErrorException(code, message);

public sealed class ConflictException(string code, string message) : ApplicationErrorException(code, message);

/// <summary>A dependency (FHIR source, IAM, C&amp;T, storage) did not respond or answered with an error.</summary>
public sealed class DependencyUnavailableException(string dependency, string message, Exception? innerException = null)
    : ApplicationErrorException("DEPENDENCY_UNAVAILABLE", message)
{
    public string Dependency { get; } = dependency;
    public Exception? Cause { get; } = innerException;
}

public sealed class DocumentUnavailableException(string message) : ApplicationErrorException("DOCUMENT_NOT_AVAILABLE", message);
