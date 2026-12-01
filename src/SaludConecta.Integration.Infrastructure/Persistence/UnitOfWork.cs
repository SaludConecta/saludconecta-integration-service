using Microsoft.EntityFrameworkCore;
using Npgsql;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Domain.Shared;
using SaludConecta.Integration.Infrastructure.Persistence.Configurations;

namespace SaludConecta.Integration.Infrastructure.Persistence;

public sealed class UnitOfWork(IntegrationDbContext context) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                                                   {
                                                       SqlState: PostgresErrorCodes.UniqueViolation,
                                                       ConstraintName: IntegrationRunConfiguration.RunningRunIndex
                                                   })
        {
            throw new ConflictException("RUN_ALREADY_RUNNING", "Ya hay una actualización en curso para este paciente.");
        }
    }
}
