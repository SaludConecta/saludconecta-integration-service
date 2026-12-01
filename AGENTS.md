# AGENTS.md: saludconecta-integration-service (Clinical Integration)

## Contexto del proyecto
SaludConecta es una capa de interoperabilidad clínica para la red del MINSA. Lee información de los sistemas de historia clínica (SIHCE) mediante HL7 FHIR en modo solo lectura y la presenta a profesionales autorizados (portal web) y a pacientes (app móvil). El paciente controla quién accede mediante consentimientos, y todo acceso queda auditado con evidencia verificable.

Es un proyecto académico (curso Arquitecturas Emergentes, UPC) que se desarrolla **como si fuera real**. El entregable es un **MVP demostrable**: las fuentes FHIR son servidores simulados y **todos los datos son ficticios**.

Arquitectura: 5 microservicios .NET (uno por bounded context), cada uno con su **propia base de datos PostgreSQL**, comunicados por REST (síncrono) y eventos en RabbitMQ con patrón Outbox (asíncrono), detrás de un API Gateway (YARP).

| Servicio | Responsabilidad |
|---|---|
| `saludconecta-iam-service` | Cuentas, sesiones, roles, establecimientos, emisión de JWT |
| `saludconecta-consent-service` | Solicitudes de acceso, consentimientos (event sourcing), acceso de emergencia, auditoría de accesos, cadena de hashes, anclaje blockchain, notificaciones |
| `saludconecta-integration-service` | Conectores FHIR, normalización, ODS por red, hash por recurso, documentos |
| `saludconecta-consultation-service` | Búsqueda de pacientes, resumen, historial, resultados y tendencias, documentos y referencias, asistente de IA, glosario |
| `saludconecta-alerts-service` | Reglas de inconsistencia, alertas priorizadas, revisión profesional |
| `saludconecta-api-gateway` | Enrutamiento, validación de JWT, rate limiting, CORS |
| `saludconecta-anchoring-contract` | Contrato Solidity de anclaje de hashes raíz (Hardhat) |
| `saludconecta-web-app` | Portal Clínico Web (Angular) para profesionales y administradores |
| `saludconecta-mobile-app` | App del paciente (Flutter, Android) |
| `saludconecta-contracts` | **Fuente de verdad compartida**: OpenAPI, eventos, features Gherkin, inventario de pantallas, datos semilla y entorno local (Docker Compose) |

Todos los repos se clonan lado a lado en una misma carpeta; los contratos están en `../saludconecta-contracts/`.

## Este servicio
**Clinical Integration (CI)** es un dominio core. Lee información de los sistemas de origen mediante HL7 FHIR (R4, solo lectura), verifica la identidad del paciente, normaliza los recursos, gestiona versiones y duplicados, y los conserva en el **ODS** (Operational Data Store) de la red, con su procedencia y un **hash por recurso**.

**No le corresponde** decidir permisos (C&T), armar vistas para el usuario (CCC) ni evaluar reglas (Alerts).

Trazabilidad: EP003 · US013, US014 · TS005–TS008, TS022, TS023 · RF-07, RF-15 · CON06, CON17, CON18.

## Alcance FHIR del MVP (CON17)
Solo lectura de estos recursos: `Patient`, `AllergyIntolerance`, `Condition`, `MedicationStatement`, `Observation` (laboratorio y signos, para resultados y tendencias), `Encounter` (atenciones, para el historial) y `DocumentReference` (epicrisis, referencia y contrarreferencia, en PDF o imagen).
- **No se escribe** en las fuentes y no se accede a sus bases de datos (CON18).
- Vacunas (`Immunization`), terminologías y otros recursos quedan fuera del MVP. Un recurso no soportado se omite de forma controlada (TS005 E02).
- Cliente FHIR: **Firely .NET SDK** (`Hl7.Fhir.R4`).
- Fuentes del MVP: 2 servidores **HAPI FHIR** en Docker (`hapi-a`, `hapi-b`) con los datos ficticios de `../saludconecta-contracts/seed/fhir/`. Se configuran con `Fhir__Sources__N__*`. En producción, los SIHCE de la red y el RENHICE bajo demanda.
- Mapeo FHIR → modelo normalizado: **`../saludconecta-contracts/docs/normalized-resources.md`** (obligatorio).

## Modelo de dominio
- **`IntegrationRun`** (aggregate root): paciente, disparador (`MANUAL`, `CONSENT_GRANTED`, `EMERGENCY`, `SCHEDULED`), `IntegrationRunStatus` (`RUNNING`, `COMPLETED`, `FAILED`), `CoverageStatus` (`COMPLETE`, `PARTIAL`, `NONE`) y una lista de `SourceResult` (fuente, `SourceStatus`: `RESPONDED`, `UNAVAILABLE`, `ERROR`, cantidad de recursos, fecha).
- **`IntegratedResource`**: `SourceResourceKey` (fuente + id FHIR + versionId), tipo, `PatientReference`, contenido normalizado (JSON), `Provenance` (establecimiento, fecha, autor, estado de validación), `ContentHash`, fecha de integración, `ResourceIntegrationStatus`.
- **`ClinicalSource`**: fuente configurada (id, nombre, establecimiento, URL base).
- **`DocumentContent`**: documento (`DocumentReference`), tipo de contenido (`application/pdf`, `image/*`), ubicación en almacenamiento de objetos, hash y tamaño.

## Reglas de negocio
- **Identidad (TS006):** un recurso solo se asocia al paciente si el `Patient.identifier` de la fuente coincide en tipo y número de documento. Si no coincide, se descarta y se registra el motivo, sin datos clínicos.
- **Versiones y duplicados (TS008):** la clave es (fuente, id, versionId). Una misma versión no se vuelve a insertar; una versión nueva reemplaza a la anterior en las vistas, pero la anterior se conserva.
- **Hash por recurso (TS022):**
  - Al integrar se calcula `SHA-256(JCS(contenido normalizado))` y se guarda en `content_hash`.
  - Al servir por `/internal` se recalcula. Si no coincide, el recurso se excluye, se publica `IntegrityDiscrepancyDetectedEvent` y se vuelve a pedir a la fuente.
- **Fuente caída:** se conservan los resultados de las demás fuentes y la cobertura queda `PARTIAL`, indicando qué fuente no respondió (QAS13).
- **Documentos (TS023):**
  - Los metadatos se guardan siempre.
  - El contenido se descarga en la precarga; si no está descargado, se pide al abrirlo.
  - Se guarda en almacenamiento de objetos (en local, MinIO o el sistema de archivos) con su hash.
  - Si la fuente no responde y no hay copia, el documento se marca como no disponible.
  - La contrarreferencia se vincula a su referencia por `DocumentReference.relatesTo[].target.identifier`, que se cruza con el `masterIdentifier` de documentos de **cualquier** fuente (la referencia y la contrarreferencia suelen estar en fuentes distintas).
  - Almacenamiento: MinIO (compatible con S3), configurado con `Storage__*`.
- **Precarga:** al recibir `ConsentGrantedEvent` o `EmergencyAccessGrantedEvent` se ejecuta un `IntegrationRun` del paciente. Además hay una sincronización programada de los pacientes con consentimiento vigente (cada 6 h, configurable).
- Antes de un `integration-run` manual se valida la autorización con C&T (`authorizations/check`) y se registra el acceso.
- Timeouts por fuente de 5 s, con reintentos con backoff y circuit breaker por fuente (`Microsoft.Extensions.Http.Resilience`).

## Contrato
### Endpoints públicos
| Método | Ruta | Rol | US |
|---|---|---|---|
| POST | `/api/v1/integration-runs` | PROFESSIONAL | US013 |
| GET | `/api/v1/integration-runs/{runId}` | PROFESSIONAL | US013 |
| GET | `/api/v1/integration-runs/{runId}/sources` | PROFESSIONAL | US014 |
| GET | `/api/v1/patients/{patientId}/integration-status` | PROFESSIONAL | US014 |

### Endpoints internos
| Método | Ruta | Consumidor | Propósito |
|---|---|---|---|
| GET | `/internal/v1/patients/{patientId}/integrated-resources?type=` | CCC, Alerts | Recursos normalizados con procedencia y versión; solo los que pasan la verificación de hash |
| GET | `/internal/v1/documents/{documentId}/content` | CCC | Contenido del documento (desde la caché o desde la fuente) |

### Dependencias
- IAM `GET /internal/v1/users/{userId}`: documento del paciente, para buscar por identificador en FHIR.
- C&T `authorizations/check` y `access-records`: solo para el run manual.

### Eventos
- **Publica:** `ResourcesIntegratedEvent` (patientId, runId, tipos y ids afectados), `SourceUnavailableEvent`, `IntegrityDiscrepancyDetectedEvent`, `DocumentsLinkedEvent`.
- **Consume:** `ConsentGrantedEvent`, `EmergencyAccessGrantedEvent` (C&T).

## Tablas
`integration_runs`, `source_results`, `integrated_resources` (con `content_hash`), `clinical_sources`, `document_contents`, `outbox_messages`, `inbox_messages`.
`sync_subscriptions`: pacientes con consentimiento o acceso de emergencia vigente (`patient_id`, `valid_until`), construida solo con `ConsentGrantedEvent` y `EmergencyAccessGrantedEvent`, para la sincronización programada. Solo decide qué se precarga; el acceso lo sigue decidiendo C&T.
Multi-tenant por red: todas las tablas llevan `network_id` (el MVP usa una sola red).

## Documentos de referencia (en `../saludconecta-contracts/`)
Léelos antes de implementar. Son la fuente de verdad; este archivo solo los resume.

| Archivo | Para qué |
|---|---|
| `openapi/integration-service.yaml` | **Tu contrato**: impleméntalo tal cual |
| `openapi/iam-service.yaml` | Contrato que consumes (solo lectura) |
| `openapi/consent-service.yaml` | Contrato que consumes (solo lectura) |
| `events/events.md` | Sobre, routing keys y payloads de eventos |
| `features/clinical-integration.feature` | Escenarios de aceptación: cada uno debe tener al menos un test |
| `docs/normalized-resources.md` | **Mapeo FHIR → modelo normalizado** (lo produces tú) y datos semilla |
| `seed/fhir/` | Bundles de las dos fuentes; úsalos también en los tests de integración |
| `seed/` y `local-env/README.md` | Datos demo, puertos y convención de configuración |

## Stack
- C# / **.NET 10 (LTS)**, ASP.NET Core Web API con controllers.
- **EF Core + Npgsql**, PostgreSQL 16 (base de datos propia de este servicio). Migraciones con `dotnet ef`.
- **RabbitMQ** con el cliente oficial `RabbitMQ.Client` y patrón **Outbox** propio. No se usan MediatR ni MassTransit (licencia).
- OpenAPI con `Microsoft.AspNetCore.OpenApi`, UI en `/swagger`.
- Tests: **xUnit + Moq** (unitarias) y **Testcontainers** (integración con PostgreSQL y RabbitMQ reales).
- Errores en formato **ProblemDetails (RFC 9457)**.
- Logging estructurado con `ILogger` y `correlationId` (cabecera `X-Correlation-Id`, propagada en llamadas y eventos).

## Estructura (Clean Architecture)
```
src/
  SaludConecta.Integration.Domain/          # Agregados, entidades, value objects, enums, eventos de dominio, interfaces de repositorio. Sin dependencias externas.
  SaludConecta.Integration.Application/     # Commands, Queries, Handlers, puertos (interfaces) hacia infraestructura. Sin HTTP ni EF.
  SaludConecta.Integration.Infrastructure/  # EF Core (DbContext, configuraciones, repositorios), Outbox, consumidores RabbitMQ, clientes HTTP, adaptadores.
  SaludConecta.Integration.Interfaces/      # API: Controllers, Resources (DTO), Assemblers, Program.cs, middlewares.
tests/
  SaludConecta.Integration.UnitTests/
  SaludConecta.Integration.IntegrationTests/
Dockerfile                            # multi-stage, expone 8080 (lo usa el perfil "apps" de local-env)
```
Reglas de dependencia: `Domain` ← `Application` ← `Infrastructure` / `Interfaces`. Domain no referencia a nadie. Application no contiene lógica HTTP. Los controllers solo traducen (Resource → Command/Query → Resource) y delegan.

Patrón de casos de uso (sin librería): `ICommandHandler<TCommand, TResult>` y `IQueryHandler<TQuery, TResult>` propios, registrados por inyección de dependencias.

## Comandos
```bash
(cd ../saludconecta-contracts/local-env && docker compose up -d)   # infraestructura compartida + 2 servidores HAPI FHIR simulados (Fuente A :8091, Fuente B :8092)
dotnet restore
dotnet build
dotnet test                               # unitarias + integración (requiere Docker para Testcontainers)
dotnet ef migrations add <Name> -p src/SaludConecta.Integration.Infrastructure -s src/SaludConecta.Integration.Interfaces
dotnet run --project src/SaludConecta.Integration.Interfaces
```
Configuración por variables de entorno, siguiendo la convención de `../saludconecta-contracts/local-env/README.md` (`ConnectionStrings__Default`, `RabbitMq__*`, `Auth__*`, `Services__*`, `ServiceClient__*`). `appsettings.Development.json` solo lleva valores locales ficticios que apuntan a `localhost`. Puerto local: **5103** (en Docker, 8080).

## Autenticación y autorización (contrato común)
- JWT firmado con **RS256** por IAM. Los servicios lo validan con las claves de `GET <IAM_BASE_URL>/.well-known/jwks.json` (issuer `saludconecta-iam`, audience `saludconecta-api`).
- Claims: `sub` (accountId), `role` (`PATIENT` | `PROFESSIONAL` | `ADMIN`), `establishmentId` (solo profesionales y administradores), `patientId` (solo pacientes), `sid` (sessionId).
- Access token de 10 min y refresh token de 8 h (rotativo).
- El Gateway valida el JWT, pero **cada servicio lo vuelve a validar** (defensa en profundidad).
- Rol `PATIENT`: solo puede consultar recursos con su propio `patientId` (titularidad).
- Rol `PROFESSIONAL`: requiere un consentimiento vigente o un acceso de emergencia vigente sobre el paciente (lo decide C&T).
- Rol `ADMIN`: gestiona el personal y revisa los accesos de emergencia; **no** ve datos clínicos.
- Llamadas internas (`/internal/v1/*`): token de servicio (client credentials emitido por IAM, claim `role=SERVICE`). El Gateway nunca expone `/internal`.

## Reglas que nunca se rompen
1. **Ningún dato clínico se entrega sin autorización y auditoría confirmadas.** Antes de responder con información clínica se llama a `POST /internal/v1/authorizations/check` y a `POST /internal/v1/access-records` (Consent & Traceability). Si la auditoría falla, la consulta se rechaza. Una sesión válida **no** reemplaza esta verificación.
2. **"No disponible" no significa ausencia clínica.** Si una fuente no respondió o no hay datos, se informa "Información no disponible", nunca "Sin alergias" o similar. La cobertura parcial se marca como `PARTIAL`.
3. **Los registros de origen nunca se modifican.** SaludConecta solo lee FHIR; las observaciones y revisiones se guardan aparte.
4. **El asistente de IA no diagnostica ni recomienda tratamientos.** Solo localiza datos autorizados y explica términos del glosario.
5. **Los datos clínicos nunca se escriben en logs**, eventos ni mensajes de error. En los logs solo van identificadores y el `correlationId`.
6. **Ningún servicio accede a la base de datos de otro.** Solo se usan sus APIs o eventos.
7. **Solo datos ficticios.** No se suben secretos, credenciales ni datos reales al repositorio.

## Formato de eventos (RabbitMQ)
Exchange `saludconecta.events` (tipo topic). Routing key = nombre del evento en kebab-case (`consent-granted`). Cola por consumidor: `<servicio>.<evento>`.
```json
{ "eventId": "uuid", "eventType": "ConsentGrantedEvent", "version": 1,
  "occurredAt": "2026-12-01T15:00:00Z", "correlationId": "uuid",
  "producer": "consent-service", "payload": { } }
```
El `payload` solo lleva identificadores y metadatos, **nunca datos clínicos**. Para cambiar un evento se crea una nueva `version`; no se rompe la anterior.

## Convenciones de código (cap. VII, 7.1.3 del informe)
- Todo el código, rutas, tablas y commits en **inglés**. Textos para el usuario y documentación funcional en español.
- Nombres de clases y métodos públicos en PascalCase; interfaces con `I`; campos privados en `_camelCase`; métodos asíncronos con sufijo `Async`.
- Sufijos: `Controller`, `Resource` (DTO HTTP), `Command`, `Query`, `CommandHandler`, `QueryHandler`, `Repository`, `Event` (sustantivo + verbo en pasado: `ConsentGrantedEvent`).
- Tablas y columnas en `snake_case`.
- No se usan abreviaturas ambiguas (`cmd`, `svc`, `mgr`, `dataObj`).
- Los eventos de integración se publican **solo** mediante la Outbox (tabla `outbox_messages`, en la misma transacción que el cambio). Ningún handler publica directamente en RabbitMQ.
- Los consumidores son **idempotentes**: tabla `inbox_messages` con el `eventId` procesado.
- Códigos HTTP: 200, 201, 204, 400 (validación), 401 (sin autenticar), 403 (sin permiso o consentimiento), 404, 409 (conflicto de estado), 503 (fuente FHIR o IA no disponible).
- Tests: clase `<Clase>Tests`, método `Should_<Resultado>_When_<Condición>`. Las pruebas unitarias no usan base de datos ni servicios reales.

## Git y flujo de trabajo
- **GitFlow**: `main`, `develop`, `feature/<id>-<descripcion>` (ej. `feature/US008-consent-grant`), `release/<semver>`, `hotfix/<descripcion>`. Las ramas feature se crean desde `develop`.
- **Conventional Commits** en inglés: `feat(consent): add revoke endpoint`. No se aceptan mensajes como "cambios" o "update".
- Toda integración a `develop` o `main` es por pull request, con build y tests en verde en GitHub Actions.

## Definición de terminado
- [ ] Cumple los escenarios de la US/TS en `../saludconecta-contracts/features/`.
- [ ] Respeta exactamente `../saludconecta-contracts/openapi/` y `events/events.md` (nombres, tipos, códigos HTTP).
- [ ] Tiene tests unitarios del dominio y de los handlers, y un test de integración del endpoint.
- [ ] No hay datos clínicos en logs ni secretos en el código.
- [ ] `dotnet build` y `dotnet test` pasan sin advertencias nuevas.

## Lo que el agente NO debe hacer
- **Editar `../saludconecta-contracts/`.** Si el contrato no alcanza o tiene un error, detente y descríbelo; el equipo lo cambia allí.
- Implementar rutas, campos o eventos que no estén en el contrato.
- Acceder a la base de datos de otro servicio o duplicar sus reglas de negocio.
- Agregar dependencias con licencia comercial o no revisada.
- Inventar campos que no existen en el contrato o en el informe. Ante una duda de negocio, **preguntar** en vez de suponer.
- Desactivar validaciones de seguridad, auditoría o integridad para que un test pase.
