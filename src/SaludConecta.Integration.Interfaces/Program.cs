using Microsoft.AspNetCore.Mvc;
using SaludConecta.Integration.Application;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Infrastructure;
using SaludConecta.Integration.Infrastructure.Persistence;
using SaludConecta.Integration.Interfaces.Middleware;
using SaludConecta.Integration.Interfaces.Security;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var problem = context.HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Mvc.Infrastructure.ProblemDetailsFactory>()
                .CreateValidationProblemDetails(context.HttpContext, context.ModelState, StatusCodes.Status400BadRequest, "Solicitud inválida");
            return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        };
    });
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        var correlation = context.HttpContext.RequestServices.GetRequiredService<ICorrelationContext>();
        context.ProblemDetails.Extensions["correlationId"] = correlation.CorrelationId;
        context.ProblemDetails.Type ??= $"https://httpstatuses.io/{context.ProblemDetails.Status}";
        context.ProblemDetails.Extensions.Remove("traceId");
    });
builder.Services.AddExceptionHandler<ApplicationExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<IntegrationDbContext>();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "SaludConecta Clinical Integration v1");
    options.RoutePrefix = "swagger";
});

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

/// <summary>Entry point, public for integration tests.</summary>
public partial class Program;
