# saludconecta-integration-service

Servicio **Clinical Integration** de SaludConecta (MVP académico, todos los datos son ficticios). Lee información clínica de las fuentes HL7 FHIR R4 en modo solo lectura, verifica la identidad del paciente, normaliza los recursos y los conserva en el ODS con su procedencia y un hash por recurso.

El detalle de reglas, contrato y convenciones está en [`AGENTS.md`](AGENTS.md). Los contratos viven en `../saludconecta-contracts/`.

## Requisitos
- .NET SDK 10 (`global.json`).
- Docker (PostgreSQL, RabbitMQ y HAPI FHIR del entorno local; Testcontainers en las pruebas).
- El repo `saludconecta-contracts` clonado al lado de este (las pruebas leen `seed/fhir/`).

## Ejecutar en local
```bash
(cd ../saludconecta-contracts/local-env && docker compose up -d postgres rabbitmq hapi-a hapi-b)
../saludconecta-contracts/seed/fhir/load.sh
dotnet run --project src/SaludConecta.Integration.Interfaces     # http://localhost:5103/swagger
```
Las migraciones se aplican al iniciar (`Database__MigrateOnStartup`, activado por defecto). El run manual necesita IAM (`:5101`) y Consent (`:5102`).

Almacenamiento de documentos: `Storage__Provider=Minio` (por defecto) o `FileSystem` con `Storage__RootPath`.

> La imagen `minio/minio` ya no se puede descargar de Docker Hub. Mientras `local-env` no se actualice, puedes levantar MinIO con la imagen de Chainguard (necesita `--user 0` para escribir en `/data`):
> ```bash
> docker run -d --name minio --user 0 -p 9000:9000 -p 9001:9001 -e MINIO_ROOT_USER=saludconecta -e MINIO_ROOT_PASSWORD=saludconecta_local cgr.dev/chainguard/minio:latest server /data --console-address ":9001"
> ```
> O usar `Storage__Provider=FileSystem`.

Broker administrado (por ejemplo, CloudAMQP): además de `RabbitMq__Host/Username/Password`, configura `RabbitMq__VirtualHost` (en CloudAMQP es igual al usuario), `RabbitMq__UseTls=true` y `RabbitMq__Port=5671`. En local se usan los valores por defecto (`/`, sin TLS, puerto 5672).

## Pruebas
```bash
dotnet test     # unitarias + integración (Testcontainers: PostgreSQL 16, RabbitMQ y MinIO reales)
```
Las pruebas de integración usan fuentes FHIR simuladas en memoria con los bundles de `seed/fhir/`, y fakes de IAM y C&T. Cada escenario de `features/clinical-integration.feature` tiene al menos una prueba.

## Estructura
```
src/
  SaludConecta.Integration.Domain/          agregados, value objects, JCS + SHA-256, interfaces de repositorio
  SaludConecta.Integration.Application/     commands, queries, handlers y puertos
  SaludConecta.Integration.Infrastructure/  EF Core, Outbox/Inbox, RabbitMQ, Firely FHIR, IAM/C&T, MinIO
  SaludConecta.Integration.Interfaces/      controllers, resources, assemblers, JWT, ProblemDetails
tests/
  SaludConecta.Integration.UnitTests/
  SaludConecta.Integration.IntegrationTests/
```
