# ALWON — PLATFORM BLUEPRINT v3.1.L1

## Wave 1 — Foundation (Execution-Ready, Blueprint-Compliant)

---

# 0. 🔥 DEFINICIÓN CORRECTA DE L1 (NO AMBIGUA)

---

> L1 NO es “MVP simple”.
> Es:
> **El sistema mínimo que cumple todos los principios no negociables del blueprint**

---

# 0. 🎯 DEFINICIÓN FINAL (INMUTABLE)

---

> L1 es el sistema mínimo que:

* ✔ Cumple TODOS los principios del blueprint
* ✔ Soporta operación real
* ✔ es resiliente
* ✔ es observable
* ✔ es gobernable
* ✔ Puede evolucionar a L2–L5 sin refactor estructural
* ✔ Transacción completa (cart → payment → receipt)
* ✔ Inventario consistente
* ✔ Event backbone funcional
* ✔ Edge resiliente
* ✔ Trazabilidad completa (event + ledger)
* ✔ Fallback operativo

---

# 1. 🧱 REPOS + ARQUITECTURA REAL (CON DSR)

---

## 1.1 Monorepo estructurado (definitivo)

```plaintext
alwon-platform/
 ├── services/             # Código backend (.NET)
 │   └── core-api/         # Modular Monolith (Wave 1)
 ├── infra/                # Terraform (multi-cloud)
 ├── k8s/                  # Manifests base + Helm
 ├── edge/                 # Edge runtime
 ├── contracts/            # Event schemas
 ├── platform/             # CI/CD, scripts, tooling
```

---

## 1.2 core-api (DSR enforced)

```plaintext
core-api/
    src/
     ├── Domain/
     │   ├── Cart/
     │   ├── Payment/
     │   ├── Inventory/
     │   ├── Visit/
     │   ├── LP/
     │   ├── MasterData/
     │
     ├── Application/
     │   ├── Commands/
     │   ├── Queries/
     │   ├── Behaviors/
     │
     ├── Infrastructure/
     │   ├── Persistence/
     │   ├── Messaging/
     │   ├── PSP/
     │
     ├── API/
     │   ├── Controllers/
     │   ├── Contracts/
 ├── tests/
 ├── DOCKERFILE
 ├── README.md
```

## 1.3 infra/

```plaintext
infra/
 ├── modules/
 │   ├── kubernetes/
 │   ├── postgres/
 │   ├── networking/
 │   ├── storage/
 │   ├── observability/
 │
 ├── envs/
 │   ├── dev/
 │   ├── staging/
 │   ├── prod/
```

---

## 1.4 k8s/

```plaintext
k8s/
 ├── base/
 │   ├── namespace.yaml
 │   ├── ingress.yaml
 │
 ├── services/
 │   ├── core-api/
 │   ├── cart/
 │   ├── payment/
 │
 ├── platform/
 │   ├── postgres/
 │   ├── nats/
 │   ├── redis/
```

---

## 1.5 contracts/

```plaintext
contracts/
 ├── events/
 │   ├── cart.updated.json
 │   ├── payment.authorized.json
 │
 ├── schemas/
 │   ├── base-event.json
```

---

## 1.6 edge/

```plaintext
edge/
 ├── runtime/
 ├── ingestion/
 ├── inference/
 ├── sync-agent/
```

---

## 1.7 Pipelines (MANDATORIOS)

* AuthorizationBehavior
* DomainEventDispatchBehavior
* ExceptionHandlingBehavior
* IdempotencyBehavior
* LoggingBehavior
* MetricsBehavior
* PipelineInstanceCache
* TransactionBehavior
* ValidationBehavior

👉 Esto NO es opcional (Blueprint exige control operacional)

---

# 2. 🧬 TERRAFORM — REAL (NO PLACEHOLDER) — MANIFESTS

---

## 2.1 Reglas obligatorias

* Remote state ✔
* Locking ✔
* Envs separados ✔
* Variables versionadas ✔

---

## 2.2 Infra mínima L1 (Build Now)

* Kubernetes cluster
* PostgreSQL
* Networking
* Object storage (evidence)

---

## 2.3 Reglas adicionales

```plaintext
- drift detection enabled
- plan required before apply
- environment isolation strict
```

---

## 2.4 State

```plaintext
remote + locked
```

---

# 3. ☸️ KUBERNETES — PRODUCTION L1 (NO DEMO)

---

## 3.1 Namespaces (alineados a dominios reales)

```plaintext
alwon-core
alwon-messaging
alwon-data
alwon-observability
```

---

## 3.2 Workloads obligatorios (Build Now)

| Workload           | Tipo        |
| ------------------ | ----------- |
| core-api           | Deployment  |
| nats               | StatefulSet |
| postgres           | Managed     |
| reconciliation-job | CronJob     |

---

## 3.3 Health & SRE baseline

TODOS los servicios deben exponer:

```plaintext
/health/live
/health/ready
/metrics (Prometheus)
/info (version + commit)
```

---

## 3.4 Namespace Example

```yaml
apiVersion: v1
kind: Namespace
metadata:
  name: alwon-core
```

---

## 3.5 core-api Deployment

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: core-api
spec:
  replicas: 2
  template:
    spec:
      containers:
      - name: core-api
        image: ghcr.io/alwon/core-api:latest
        ports:
        - containerPort: 8080
        readinessProbe:
          httpGet:
            path: /health/ready
            port: 8080
        livenessProbe:
          httpGet:
            path: /health/live
            port: 8080
```

---

## 3.6 Service

```yaml
apiVersion: v1
kind: Service
metadata:
  name: core-api
spec:
  selector:
    app: core-api
  ports:
  - port: 80
```

---

## 3.7 Ingress

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: alwon-ingress
spec:
  rules:
  - host: api.alwon.io
```

---

## 3.8 NATS

```bash
helm install nats nats/nats
```

---

## 3.9 CronJob (Reconciliation)

```yaml
apiVersion: batch/v1
kind: CronJob
metadata:
  name: reconciliation
spec:
  schedule: "0 2 * * *"
```

---

## 3.10 Deployment strategy

```plaintext
- Rolling updates
- Health-gated rollout
- Auto rollback on failure
```

---

## 3.11 Scaling

```plaintext
HPA:
- CPU
- request rate
```

---

## 3.12 Resource limits (MANDATORY)

```yaml
requests:
  cpu: 250m
limits:
  cpu: 1
```

---

## 3.13 Anti-pattern prohibido

❌ Scripts manuales
❌ Infra fuera de Terraform

---

# 4. 🧠 CORE PLATFORM — ALINEACIÓN EXACTA CON BLUEPRINT

---

## 4.1 Engines (NO eliminados, colapsados correctamente)

Blueprint exige:
Event + Command + State + Rules + Orchestration 

---

## Implementación L1 correcta:

| Engine        | Implementación     |
| ------------- | ------------------ |
| Event Engine  | NATS adapter       |
| Command Bus   | in-process         |
| State Engine  | Postgres + Session |
| Rules Engine  | simple             |
| Orchestration | use-case driven    |

---

## ERROR común (evitado)

❌ eliminar engines
✅ colapsarlos sin perder semántica

---

# 5. ⚡ EVENT BACKBONE — BUILD NOW (CRÍTICO)

---

## 5.1 Tecnología

* NATS

---

## 5.2 Topics obligatorios

```plaintext
cart.events
payment.events
visit.events
inventory.events
lp.events
```

---

## 5.3 Contrato CANÓNICO (OBLIGATORIO)

```json
{
  "event_id": "uuid",
  "event_type": "string",
  "schema_version": "1.0",
  "occurred_at": "datetime",
  "store_id": "string",
  "visit_id": "string",
  "trace_id": "string",
  "command_id": "string",
  "payload": {},
  "metadata": {}
}
```

## 5.4 .NET Publisher

```csharp
await _bus.PublishAsync("cart.events", evt);
```

---

## 5.5 Reglas críticas

* idempotencia obligatoria
* ordering por visit_id
* logging estructurado

---

---

## 5.6 Idempotency (MANDATORY)

```csharp
if (_idempotencyStore.Exists(commandId))
    return;

await _handler.Execute(command);
await _idempotencyStore.Save(commandId);
```

---

## 5.7 Outbox Pattern (MANDATORY)

> **Regla de oro:** un evento de dominio NO se publica hasta que el cambio
> de estado esté committeado. Y el cambio de estado NO se committea sin
> el evento persistido. Una sola transacción cubre ambos.

---

### 5.7.1 Flujo garantizado

```plaintext
BEGIN TX
  ├── mutate aggregate (state change)
  ├── insert evento en outbox
COMMIT TX

[dispatcher async]
  ├── lee outbox pendiente (FOR UPDATE SKIP LOCKED)
  ├── publica a NATS (5.1)
  └── marca dispatched_at
```

Garantías:

* **No lost events** — el evento vive en la misma TX que el estado.
* **No dual-write inconsistency** — NO hay `SaveChanges + PublishAsync`
  como pasos separados.
* **At-least-once publishing** — la idempotencia aguas abajo
  (5.6 / 19A.1) absorbe reentregas.

---

### 5.7.2 Schema mínimo

```sql
CREATE TABLE outbox_event (
  event_id       UUID        PRIMARY KEY,
  store_id       TEXT        NOT NULL,
  event_type     TEXT        NOT NULL,
  schema_version TEXT        NOT NULL,
  payload        JSONB       NOT NULL,
  metadata       JSONB       NOT NULL,
  occurred_at    TIMESTAMPTZ NOT NULL,
  dispatched_at  TIMESTAMPTZ,
  attempts       INT         NOT NULL DEFAULT 0,
  last_error     TEXT
);
CREATE INDEX ON outbox_event (dispatched_at) WHERE dispatched_at IS NULL;
```

---

### 5.7.3 Dispatcher loop

```csharp
while (!ct.IsCancellationRequested)
{
    var batch = await _outbox.FetchPendingAsync(size: 100, ct);
    foreach (var evt in batch)
    {
        try
        {
            await _bus.PublishAsync(evt.TopicForType(), evt, ct);
            await _outbox.MarkDispatchedAsync(evt.EventId, ct);
        }
        catch (Exception ex)
        {
            await _outbox.RecordFailureAsync(evt.EventId, ex, ct);
            // backoff + eventual DLQ (ver 19A.4)
        }
    }
    await Task.Delay(_pollInterval, ct);
}
```

---

### 5.7.4 Reglas

* `DomainEventDispatchBehavior` (1.7) escribe en `outbox_event`, **nunca**
  publica directo al bus.
* Publicación directa a NATS desde un handler está **prohibida**.
* Dispatcher corre como `BackgroundService` con lease para single-writer
  en multi-replica.
* Outbox comparte política de DLQ con 19A.4 (3 intentos → dead letter + alert).

---

# 5A. 📜 COMMAND MODEL (MANDATORY)

---

## 5A.1 Posición arquitectónica

> Los **comandos son el único canal legítimo de escritura**.
> Los eventos son el resultado de un comando aplicado, nunca su sustituto.

Todo write del sistema (API, edge, jobs internos) entra por un comando tipado
que atraviesa el pipeline de 1.7. No existen mutaciones "laterales".

---

## 5A.2 Command Contract (CANÓNICO)

```json
{
  "command_id": "uuid",
  "command_type": "string",
  "schema_version": "1.0",
  "timestamp": "datetime",
  "trace_id": "string",
  "visit_id": "string",
  "store_id": "string",
  "actor_id": "string",
  "payload": {},
  "metadata": {}
}
```

---

## 5A.3 Reglas (NO NEGOCIABLE)

* Todas las escrituras entran por comandos (no hay writes "sueltos" desde controllers)
* `idempotency_key = command_id` — scope `(store_id, command_type, command_id)`
* `commands ≠ events`:
  * Comando = intención (imperativo) → `AuthorizePayment`
  * Evento = hecho (pasado, inmutable) → `payment.authorized.v1`
* Todo comando exitoso produce ≥1 evento de dominio
* Todo comando retorna estado semántico: `accepted | rejected | duplicate`
* `rejected` es determinístico (validación / política) — nunca timeout

---

## 5A.4 Pipeline obligatorio (reusa 1.7)

```plaintext
ValidationBehavior
  → AuthorizationBehavior
    → IdempotencyBehavior      ← key = command_id
      → TransactionBehavior
        → Handler
          → DomainEventDispatchBehavior
```

---

## 5A.5 API entry point

```plaintext
POST /commands
```

Los endpoints mutantes de la sección 10 son **alias tipados** sobre `/commands`,
no canales paralelos. Un request a `POST /payments/authorize` construye
internamente un `authorize.payment.v1` y atraviesa el mismo pipeline.

---

## 5A.6 Naming

```plaintext
verb.aggregate.vN       e.g.  authorize.payment.v1
                              reserve.inventory.v1
                              close.cart.v1
```

Simétrico al event naming (`domain.action.vN`) con semántica imperativa.

---

## 5A.7 Evolución

| Nivel | Transporte             |
|-------|------------------------|
| L1    | Command Bus in-process |
| L2    | Command Bus distribuido (sin reescribir handlers) |
| L3+   | CQRS completo con Command Gateway |

El contrato (5A.2) **no cambia** entre niveles — garantía contractual.

---

# 5B. 🔒 TRANSACTION BOUNDARIES (MANDATORY)

---

## 5B.1 Regla fundamental

> **1 comando = 1 transacción.**

Una transacción abarca **exactamente**:

```plaintext
BEGIN TX
  ├── mutación del aggregate root (un solo aggregate)
  ├── persistencia de eventos de dominio en outbox (5.7)
  ├── actualización del read model denormalizado ligado (18A.4)
COMMIT TX
```

Orquestada por `TransactionBehavior` (1.7). No existe otro camino de
escritura.

---

## 5B.2 Prohibiciones (NO NEGOCIABLE)

```plaintext
❌ Cross-aggregate transactions (un comando tocando 2 aggregates)
❌ Publicar a NATS dentro de la transacción
❌ Llamadas a sistemas externos (PSP, WA) dentro de la transacción
❌ SaveChangesAsync manuales fuera del TransactionBehavior
❌ Projections asíncronas escribiendo en la misma TX
```

---

## 5B.3 Coordinación entre aggregates

* Un cambio que abarca varios aggregates se modela como **cadena de
  comandos** conectada por eventos (saga ligera L1).
* Cada eslabón = 1 comando = 1 TX = 1 aggregate.
* Consistencia final garantizada por outbox (5.7) + idempotencia (19A).

---

## 5B.4 Integración con llamadas externas

```plaintext
COMMIT TX (estado local + outbox)
   │
   ▼
Dispatcher publica evento
   │
   ▼
Handler aguas abajo invoca PSP / WA / etc.
```

Las llamadas externas viven **fuera** de la TX original, aisladas por
adaptadores (19B) y protegidas por retry + circuit breaker (19A).

---

# 6. 💰 COMMERCE — BUILD NOW (MOAT)

---

## Obligatorio (Blueprint punto 5)

* Cart ✔
* Payment ✔
* Ledger ✔
* Reconciliation ✔

---

## 6.1 Payment (Production-grade)

* retry policy
* timeout handling
* PSP abstraction
* idempotency strict

---

## 6.2 Ledger

NO es opcional:

👉 es el sistema de verdad financiera

---

## 6.3 Reconciliation (L1-lite)

* T+1
* diff detection

---

# 6A. 🔁 STATE MANAGEMENT (LIFECYCLES)

---

## 6A.1 Posición arquitectónica

Toda entidad con lifecycle no trivial DEBE declarar su máquina de estados de
forma **explícita y ejecutable** en el aggregate. Transiciones no declaradas
son rechazadas por el dominio (guard en el aggregate, no en el controller).

---

## 6A.2 Payment (MANDATORY)

```plaintext
PAYMENT STATE MACHINE

CREATED ──► AUTHORIZED ──► CAPTURED
   │            │              │
   ▼            ▼              ▼
 FAILED       FAILED        REFUNDED   (L2)
```

**Transiciones válidas:**

| From       | To         | Trigger (command)        | Evento resultante       |
|------------|------------|--------------------------|-------------------------|
| (init)     | CREATED    | `create.payment.v1`      | `payment.created.v1`    |
| CREATED    | AUTHORIZED | `authorize.payment.v1`   | `payment.authorized.v1` |
| CREATED    | FAILED     | PSP reject / timeout     | `payment.failed.v1`     |
| AUTHORIZED | CAPTURED   | `capture.payment.v1`     | `payment.captured.v1`   |
| AUTHORIZED | FAILED     | capture reject           | `payment.failed.v1`     |
| CAPTURED   | REFUNDED   | `refund.payment.v1` (L2) | `payment.refunded.v1`   |

**Invariantes:**

* `CAPTURED` y `FAILED` son terminales.
* Un reintento tras `FAILED` se modela como **nuevo** `payment_id`, nunca
  como transición inversa.
* `REFUNDED` NO es L1 (reservado L2).

---

## 6A.3 Cart (RECOMENDADO)

```plaintext
OPEN ──► CHECKOUT ──► CLOSED
  │          │
  ▼          ▼
ABANDONED  EXPIRED
```

* `OPEN`: admite add/remove items.
* `CHECKOUT`: carrito congelado, solo acepta `authorize.payment.v1`.
* `CLOSED`: terminal, ligado a `payment.captured.v1`.
* `ABANDONED`: TTL de sesión sin checkout (configurable).
* `EXPIRED`: TTL absoluto superado.

---

## 6A.4 Visit (RECOMENDADO)

```plaintext
ACTIVE ──► ENDED
   │         │
   ▼         ▼
EXPIRED   DISPUTED
```

* `ACTIVE`: aggregate root que correlaciona todos los comandos de la sesión.
* `ENDED`: cerrada tras `validate.exit.v1`.
* `DISPUTED`: abierta por LP incident (bloquea `ENDED` hasta resolución).
* `EXPIRED`: sin actividad superior al TTL de sesión.

---

## 6A.5 Reglas transversales

```plaintext
- Aggregate valida transición ANTES de persistir
- Evento emitido ES la transición (source of truth, no el flag en tabla)
- No "estados implícitos" (null, flags booleanos ad-hoc) → reject en review
- Toda transición queda registrada en el ledger de eventos (trazabilidad)
```

---

# 7. 📦 INVENTORY — BUILD NOW

---

## Obligatorio (Blueprint)

* RT Inventory ✔
* Reservation ✔
* OOS detection ✔

---

## Regla clave

> Inventory SIEMPRE consistente antes que rápido

---

# 8. 📲 EXPERIENCE — BUILD NOW

---

## Obligatorio

* WhatsApp transactional ✔ 
* Kiosko UX✔

---

## Regla

> WA no es canal, es interfaz principal

---

# 9. 📡 EDGE RUNTIME — FOUNDATION REAL - FLEET MANAGEMENT

---

## Obligatorio (Build Now)

* Sensor abstraction ✔
* Tracking ✔
* Pick/Put ✔

---

## NO permitido

❌ depender solo de cloud

---

## Offline obligatorio

* queue persistente
* replay ordenado

## Estructura mínima

```plaintext
edge-runtime
 ├── ingestion
 ├── perception
 ├── queue
 ├── sync
```

## Docker

```yaml
services:
  edge-runtime:
    image: alwon/edge-runtime
```

---

## Capabilities

```plaintext
- version tracking
- remote updates
- heartbeat
```

---

## Monitoring

```plaintext
edge health per store
```

---

# 10. 📡 APIs MÍNIMAS (NO NEGOCIABLE)

---

Blueprint 7.2 

```plaintext
POST /commands
GET /carts/{visit_id}
POST /payments/authorize
POST /payments/capture
POST /checkout/validate-exit
GET /inventory/positions
POST /inventory/reserve
GET /replenishment/suggestions
POST /receiving/checkin
GET /lp/incidents
POST /wa/send-receipt
GET /analytics/kpis
```

---

## Regla

👉 Si una API falta → sistema incompleto

---

# 11. 🔄 CI/CD — GITHUB ACTIONS

---

## 11.1 Build + Test + Push

```yaml
- dotnet restore
- dotnet test
- docker build
- docker push
```

---

## 11.2 Deploy

```yaml
kubectl apply -f k8s/
```

---

## 11.3 Terraform

```yaml
terraform init
terraform apply
```

---

## 11.4 Pipeline obligatorio

```plaintext
build → test → security scan → docker → deploy
```

---

## 11.5 Gates

* tests must pass
* contracts validated
* schema compatibility checked

---

## 11.6 Evolución

* ArgoCD (GitOps)
* environment promotion

---

# 12. 🧪 ARRANQUE ARQUITECTÓNICO (CRÍTICO)

---

Blueprint punto 8 

---

## L1 DEBE SER:

👉 Modular Monolith + Broker

---

## NO permitido

❌ microservices
❌ service mesh

---

## Evolución prevista

| L1       | L3                  |
| -------- | ------------------- |
| monolith | servicios separados |
| NATS     | Kafka               |

---

# 13. 🔐 SECURITY + SRE (NO OPCIONAL)

---

## L1 mínimo

* TLS
* JWT
* secrets management
* audit logs

---

## Observabilidad obligatoria

* tracing (OpenTelemetry recomendado)
* logs estructurados
* métricas negocio + técnicas

---

## 13.1 JWT — validación estricta (MANDATORY)

```plaintext
- Algoritmo permitido : RS256 / ES256 (HMAC prohibido en producción)
- Claims validados    : iss, aud, exp, nbf, iat, sub, store_id
- Clock skew          : ±60s máximo
- Reject inmediato si : iss/aud no coinciden, firma inválida, token expirado
- store_id del token = store_id de comando/query (18B.3) — mismatch → 403
```

JWKS cacheado con TTL ≤ 10 min + refresh on key-id miss. NO se acepta
token sin `kid` o sin `aud`.

---

## 13.2 Secrets — rotación

| Secret                  | Rotación          | Mecanismo                                 |
|-------------------------|-------------------|-------------------------------------------|
| JWT signing key         | 90 días           | dual-key durante ventana de rollover      |
| DB credentials          | 90 días           | secret manager, pods reload on SIGHUP     |
| PSP API keys            | 180 días o breach | out-of-band + feature flag rollout        |
| Service-to-service mTLS | 30 días           | cert-manager + automated reissue          |
| Encryption-at-rest KMS  | proveedor         | KMS-managed                               |

Reglas:

* **Ningún secret en el repo**, `.env` ni ConfigMap. Solo secret manager.
* Rotación automatizada; manual = excepción auditada.
* Revocación instantánea soportada (kill-switch del token / key).

---

## 13.3 Rate limiting + auth

El rate limiter (22A.1) corre **después** de la validación JWT, usando
`store_id` y `sub` del token como bucket keys. Un token inválido no consume
budget de un store legítimo.

Buckets específicos contra abuso de auth:

```plaintext
- /auth/login          : 5 req/min/IP
- 401 consecutivos     : exponential lockout por IP (1m → 5m → 30m)
- 5xx del IdP          : fallback fail-closed (rechazar, no permitir)
```

---

## 13.4 Threat awareness (mínimo L1)

| Amenaza                    | Mitigación L1                                           |
|----------------------------|---------------------------------------------------------|
| Replay de comando          | `idempotency_store` (19A.1) + `exp` del JWT             |
| CSRF                       | tokens no cookie-based; `Origin` check donde aplique    |
| Injection (SQL / NoSQL)    | parámetros tipados (DSR), sin raw SQL en hot path       |
| Leaked token               | rotación (13.2) + revocación vía kill-switch            |
| Cross-store data access    | enforcement `store_id` (18B.3)                          |
| DoS (volumen)              | rate limit en capas (22A.1) + circuit breakers (19A.4)  |
| Dependency compromise      | SBOM en CI (11.4), scan de CVE, pinned digests          |
| Log leakage                | PII scrubber + denylist de campos (15.3)                |

---

## 13.5 Auditoría

Eventos de auth y de cambios sensibles (feature flags, rotación, DR)
se emiten como `audit.*.v1` y entran al ledger (6.2). Retención mínima
12 meses (alinear con 15.2).

---

# 14. 💰 FINOPS (REAL)

---

## 14.1 Métricas

```plaintext
cost per store
cost per transaction
```

---

## 14.2 Controles

```plaintext
- inference throttling
- storage limits
- retention policies
```

---

# 15. 🗄️ DATA GOVERNANCE

---

## 15.1 Ownership

```plaintext
each domain owns its tables
```

---

## 15.2 Retention

```plaintext
logs → 30-90 days
events → configurable
```

---

## 15.3 Privacy

```plaintext
PII encrypted
audit logs mandatory
```

---

## 15.4 Schema Evolution (MANDATORY)

**Principio:** las migraciones son parte del release — versionadas,
reproducibles y preferiblemente backward-compatible.

**Reglas:**

```plaintext
- Herramienta  : EF Core migrations / Flyway (elegir una, aplicar siempre)
- Versionado   : secuencial, en repo (platform/migrations/NNNN_*.sql)
- Apply gate   : CI valida dry-run contra snapshot staging
- Deploy order : migración SIEMPRE precede al release del binario
```

**Clasificación de cambios:**

| Tipo                                                       | Preferencia  | Requisito                                       |
|------------------------------------------------------------|--------------|-------------------------------------------------|
| Aditivo (column nullable, new table, index CONCURRENTLY)   | ✔ preferido  | —                                               |
| Aditivo con backfill                                       | permitido    | backfill job idempotente separado               |
| Renombrado                                                 | evitar       | expand → dual-write → contract (2 releases)     |
| Drop column / drop table                                   | destructivo  | phased: deprecation → stop-write → drop         |
| Cambio de tipo                                             | destructivo  | misma política que drop                         |

**Rollout destructivo (phased):**

```plaintext
Release N   : deploy código que ya no usa la columna (expand)
Release N+1 : stop-write (solo lectura)
Release N+2 : drop column
```

Cada fase = una migración separada. Nunca se combinan en un release.

**Anti-patterns:**

```plaintext
❌ ALTER sin revisar plan (bloqueo de tablas grandes)
❌ drop + recreate con datos vivos
❌ migraciones no idempotentes (fallan al reintentar)
❌ schema drift entre envs (staging ≠ prod)
```

---

# 16. 🧪 TESTING STRATEGY (CRÍTICO)

---

## 16.1 Pirámide

```plaintext
Unit → Domain
Integration → DB + messaging
Contract → events
E2E → checkout
```

---

## 16.2 Mandatory coverage

* commands
* event handlers
* payment flows

---

# 17. 🧠 DOMAIN BOUNDARIES (DDD REAL — CRÍTICO)

---

## 17.1 Bounded Contexts (NO NEGOCIABLE)

| Context   | Ownership         | Writes         |
| --------- | ----------------- | -------------- |
| Cart      | cart state        | ONLY cart      |
| Payment   | payment lifecycle | ONLY payment   |
| Inventory | stock state       | ONLY inventory |
| LP        | incidents         | ONLY lp        |
| Visit     | session lifecycle | cross-cutting  |

---

## 17.2 Reglas

```plaintext
- No cross-domain writes
- Communication = commands or events
- Each context owns its schema
```

---

## 17.3 Aggregate Root

👉 `Visit`

---

# 18. ⚖️ CONSISTENCY MODEL (EDA CORRECTO)

---

## 18.1 Tipos de consistencia

| Tipo          | Dominios             |
| ------------- | -------------------- |
| Strong        | Payment, Ledger      |
| Eventual      | Inventory, Analytics |
| Session-bound | Cart                 |

---

## 18.2 Ordering

```plaintext
Ordering guaranteed per visit_id
```

---

## 18.3 Conflict resolution

```plaintext
- Financial → reject
- Cart → last-write-wins
- Inventory → compensate
```

---

# 18A. 📖 READ MODEL STRATEGY (CQRS LIGHT)

---

## 18A.1 Posición

L1 **no** introduce infraestructura de projection workers ni event-sourced
read stores. Los read models viven sobre las mismas tablas que las escrituras,
pero accedidas por un canal tipado separado (queries, no comandos).

---

## 18A.2 Cómo se construyen

| Fuente                  | Cuándo usar                                | Ejemplo                     |
|-------------------------|--------------------------------------------|-----------------------------|
| Direct DB read          | read model ≡ aggregate actual              | `GET /carts/{visit_id}`     |
| Denormalized table      | join complejo con coste conocido           | `GET /inventory/positions`  |
| KPI rollup table        | agregación con TTL                         | `GET /analytics/kpis`       |
| Event-built projection  | diferido — **NO en L1** (reservado L2)     | historial, analytics ricos  |

---

## 18A.3 Reglas

* **Un read model por caso de uso.** No se reutilizan proyecciones "genéricas".
* Todas las queries pasan por **DSR compiled queries** → plan cacheado,
  rendimiento estable bajo carga.
* El read path es **readonly**: repo layer fuerza `AsNoTracking` / equivalente
  y rechaza mutaciones.
* Naming: `Get{Aggregate}{UseCase}Query` (simétrico a `*Command`).

---

## 18A.4 Denormalización permitida en L1

```plaintext
- Tablas "lectura-pesada" (inventory_positions, kpi_daily) se mantienen
  por el MISMO comando que muta el estado, en la MISMA transacción.
- NO event-driven projectors en L1 (evita dual-write, lag y deriva).
- Cualquier projection asíncrona es L2+.
```

---

## 18A.5 Evolución

| Nivel | Estrategia                                                  |
|-------|-------------------------------------------------------------|
| L1    | Compiled queries + denormalización síncrona                 |
| L2    | Projectors asíncronos sobre topics existentes (5.2)         |
| L3    | Read replicas dedicadas / stores especializados (search, olap) |

La migración **no cambia el contrato de la API de lectura** (garantía).

---

# 18B. 🏢 MULTI-TENANCY STRATEGY (STORE ISOLATION)

---

## 18B.1 Modelo L1

Aislamiento **lógico** por `store_id`. NO hay infraestructura multi-tenant
(un DB compartido, un cluster, un namespace por env).

---

## 18B.2 Reglas obligatorias

```plaintext
- Toda tabla operacional: columna store_id NOT NULL
- Todo índice de consulta: store_id como prefijo (o parte de la PK)
- Todo comando: store_id en el contrato (ver 5A.2)
- Todo evento: store_id en el envelope (ver 5.3)
- Toda query: filtro store_id obligatorio (enforcement en repo layer)
```

---

## 18B.3 Enforcement

* Guard en el repo base: query sin filtro `store_id` → excepción en dev,
  reject en CI (análisis estático).
* `store_id` se carga en el session context desde el JWT scope; no es
  parámetro libre del controller.
* Logs estructurados y traces incluyen `store_id` como label (obs. 22.3).
* Rate limiting per-store (22A.1) depende de esta invariante.

---

## 18B.4 Evolución

| Nivel | Estrategia                                               |
|-------|----------------------------------------------------------|
| L1    | Lógica: filtro `store_id` + índices                      |
| L2    | Pool de schemas por tier de store (hot / cold)           |
| L3    | Sharding físico por `store_id` (hash/range)              |

La migración a L3 **no cambia el modelo de dominio**, solo el routing de
conexiones a nivel de infra.

---

# 18C. 🔀 CONCURRENCY MODEL (OPTIMISTIC)

---

## 18C.1 Estrategia L1

**Optimistic concurrency control (OCC).** NO hay locks pesimistas en el
hot path. Cada aggregate persistido lleva una versión que se valida al
commit.

---

## 18C.2 Mecanismo por canal

| Canal        | Token                  | Campo                                               |
|--------------|------------------------|-----------------------------------------------------|
| Postgres     | `row_version`          | `xmin` del sistema o columna `version BIGINT`       |
| HTTP API     | `ETag`                 | header `If-Match` obligatorio en mutaciones         |
| Event env.   | `aggregate_version`    | parte del envelope cuando aplica                    |

El repo base lee `version` al load, incluye `WHERE version = @expected`
en el UPDATE, y rechaza si afecta 0 filas.

---

## 18C.3 Conflict handling

| Dominio                          | Política                                                                             |
|----------------------------------|--------------------------------------------------------------------------------------|
| **Financiero** (Payment, Ledger) | `reject` inmediato → `409 Conflict`. **Nunca retry automático**.                     |
| Cart / inventario / sesión       | `reject` + **retry es responsabilidad del cliente** (con nuevo `command_id`).        |
| Reservation                      | `reject` + compensate (18.3).                                                        |

---

## 18C.4 Reglas

* `409 Conflict` incluye body con `expected_version` y `actual_version`
  para permitir al cliente decidir merge/retry.
* Retry server-side sobre conflictos OCC está **prohibido** (ver 19A.2).
* Dominio financiero que detecta conflicto NUNCA reintenta: es señal de
  riesgo de doble cobro / doble reserva.
* `version` es parte del contrato de lectura — el read model lo expone y
  el cliente no puede mutar sin enviarlo.

---

# 19. ❗ ERROR MODEL (SRE CRÍTICO)

---

## 19.1 Clasificación

| Tipo      | Ejemplo            |
| --------- | ------------------ |
| Transient | timeout            |
| Permanent | invalid card       |
| Business  | insufficient funds |

---

## 19.2 Retry policy

```plaintext
PSP → exponential backoff (3x)
Events → retry 3x
```

---

## 19.3 Dead-letter

```plaintext
after 3 failures → DLQ
```

---

## 19.4 Circuit breaker

```plaintext
PSP failures → open circuit
```

---

# 19A. ♻️ IDEMPOTENCY & RETRY (UNIFIED)

Esta sección es el **contrato canónico** sobre idempotencia y reintentos.
Consolida lo disperso en 5.6 (idempotency), 19.2–19.4 (retry / DLQ / CB) y
el pipeline de 1.7. Las secciones previas quedan como referencia; en caso
de divergencia, **19A gana**.

---

## 19A.1 Idempotency Rules

| Dimensión | Regla                                                         |
|-----------|---------------------------------------------------------------|
| Scope     | Command level (`command_id`)                                  |
| Key       | `(store_id, command_type, command_id)`                        |
| Storage   | Tabla `idempotency_store` (ver 19A.5)                         |
| TTL       | Configurable por command type (default 24h)                   |
| Semántica | 2ª ejecución con misma key → retorna resultado cacheado       |
| Enforce   | `IdempotencyBehavior` del pipeline (1.7) — NO por handler     |

---

## 19A.2 Retry Rules

| Origen              | Política                                                       |
|---------------------|----------------------------------------------------------------|
| **Commands (in)**   | **NO retry server-side.** Cliente reenvía con el mismo `command_id`. |
| **Events (bus)**    | Retry 3x con backoff exponencial → DLQ                         |
| **PSP (out)**       | Exponential backoff (200ms, 800ms, 3200ms), max 3 intentos     |
| **WA / externos**   | Polly policy en el adapter, jitter habilitado                  |
| **HTTP (in)**       | Reintento solo sobre 5xx / timeout — nunca sobre 4xx           |

---

## 19A.3 Separación de responsabilidades

```plaintext
Command retry          → CLIENTE  (reenvío con mismo command_id)
Event delivery retry   → BROKER / consumer pipeline (NATS + handler)
External call retry   → Polly policy en el adapter (PSP, WA, etc.)
```

No se reintenta en más de una capa simultáneamente: evita amplificación
multiplicativa de carga.

---

## 19A.4 Dead Letter + Circuit Breaker

* **Eventos**: tras 3 fallos → `{topic}.dlq` + alerta. DLQ processing
  es **manual** (o job con gate humano) — no auto-replay.
* **PSP**: circuit breaker se abre al >50% error rate en ventana de 1 min,
  se cierra tras 30s en half-open.
* **Edge → Cloud**: offline queue local es source of truth del borde;
  al reabrir, replay ordenado por `occurred_at`.

---

## 19A.5 Schema mínimo `idempotency_store`

```sql
CREATE TABLE idempotency_store (
  store_id        TEXT        NOT NULL,
  command_type    TEXT        NOT NULL,
  command_id      UUID        NOT NULL,
  result_status   TEXT        NOT NULL,   -- accepted | rejected
  result_payload  JSONB,
  created_at      TIMESTAMPTZ NOT NULL,
  expires_at      TIMESTAMPTZ NOT NULL,
  PRIMARY KEY (store_id, command_type, command_id)
);
CREATE INDEX ON idempotency_store (expires_at);
```

Cleanup job (CronJob, sección 3.2) borra filas con `expires_at < now()`.

---

# 19B. 🧱 DEPENDENCY ISOLATION (ADAPTERS)

---

## 19B.1 Principio

Toda dependencia externa (PSP, WhatsApp, edge, feature-flag service, KMS)
vive detrás de un **adaptador tipado** en `Infrastructure/`. El dominio
depende del puerto (interfaz en `Application/`), nunca del SDK.

---

## 19B.2 Reglas de aislamiento

```plaintext
- 1 adapter = 1 dependencia externa = 1 bulkhead
- Timeout explícito por llamada (sin default infinito)
- Circuit breaker por adapter (19A.4)
- Retries contenidos dentro del adapter (19A.2) — no se propagan
- Errores mapeados a taxonomía interna (Transient / Permanent / Business, 19.1)
- Ningún SDK externo aparece en firmas fuera de Infrastructure/
```

---

## 19B.3 Bulkheads L1

| Adapter             | Scope                            | Fallback                                                              |
|---------------------|----------------------------------|-----------------------------------------------------------------------|
| `IPspClient`        | autorización / captura de pago   | 503 + `kill_switch.authorize.payment.v1`; modo offline de venta (L2)  |
| `IWhatsAppClient`   | receipts / notificaciones         | reintento diferido vía outbox; NO bloquea checkout                    |
| `IEdgeSyncGateway`  | ingestion / inference             | offline queue local (9) + replay                                      |
| `IFeatureFlagStore` | kill-switches / rollout           | cache local (60s TTL) + default conservador (OFF)                     |

---

## 19B.4 No-cascade rule

El fallo de un adapter NO puede:

```plaintext
❌ Bloquear otro adapter (pools separados, sin thread-pool compartido)
❌ Tumbar el pipeline completo (fallo aislado → taxonomía → decisión dominio)
❌ Romper /health/ready (solo lo rompe degradado de dependencia crítica declarada)
❌ Abrir más de un circuit breaker por propagación
```

---

## 19B.5 Fallback obligatorio

Toda dependencia externa DEBE declarar su estrategia de degradado
documentada (19B.3). Adapter sin fallback declarado = **bug bloqueante**
de release.

---

# 20. ⚡ EVENT GOVERNANCE (PRODUCTION)

---

## 20.1 Versionado

```plaintext
schema_version required
breaking → new event type
```

---

## 20.2 Naming

```plaintext
domain.action.v1
```

---

## 20.3 Contract governance

```plaintext
contracts repo = source of truth
PR required
CI validation mandatory
```

---

# 21. 🚨 GATES (ANTES DE CODIFICAR)

---

## Debe estar definido:

* ✔ event schema
* ✔ visit_id / trace_id / command_id
* ✔ PSP strategy
* ✔ fallback strategy
* ✔ dashboards
* ✔ environments
* ✔ LP rules mínimas
* ✔ OOS rules
* ✔ contract validation
* ✔ observability
* ✔ SLOs definidos
* ✔ error model

---

## Si no está → NO se desarrolla

---

# 22. 📊 OBSERVABILITY & METRICS (SRE + BUSINESS)

---

| Métrica         | Target           |
| --------------- | ---------------- |
| Checkout p90    | < 50s            |
| Payment success | ≥ 90%            |
| Reconciliation  | 0 diff           |
| OOS latency     | < 90s            |
| Edge uptime     | 100% continuidad |

---

## 22.1 SLIs

* latency
* error rate
* throughput
* queue lag

---

## 22.2 SLOs

```plaintext
API p95 < 200ms
Payment success > 90%
Event lag < 2s
```

---

## 22.3 Correlation

```plaintext
trace_id + visit_id + command_id mandatory
```

---

## 22.4 Alerting

```plaintext
threshold + anomaly
```

---

## 22.5 Latency Budget

El target `API p95 < 200ms` de 22.2 se descompone en un presupuesto
explícito por capa. Cualquier cambio que mueva una capa fuera de su
rango consume budget de otra — no se añade budget silenciosamente.

**Breakdown base (`POST /commands`, ruta síncrona):**

| Capa                              | p95 budget | Ownership                          |
|-----------------------------------|-----------:|------------------------------------|
| Ingress + auth (JWT, rate lim)    |       20ms | plataforma / 13, 22A.1             |
| Pipeline (1.7) overhead           |       10ms | core-api                           |
| Business logic (handler)          |       50ms | dominio                            |
| DB read + write (incl. outbox)    |       50ms | persistencia / 5.7                 |
| External calls (PSP, WA, ...)     |       60ms | adapter (async > sync, ver 19B)    |
| Network / buffer                  |       10ms | infra                              |
| **Total p95**                     |  **200ms** |                                    |

**Reglas:**

```plaintext
- Cada endpoint con p95 > 200ms se trata como regresión SLO.
- Span attributes (22.3) atribuyen cada ms a una capa.
- External calls que excedan 60ms DEBEN moverse a async (evento + handler).
- DB budget incluye outbox (5.7) — es parte de la misma TX.
```

**Variantes por tipo de endpoint:**

| Endpoint type        | p95 budget |
|----------------------|-----------:|
| Query simple (cache) |       50ms |
| Query compuesta      |      150ms |
| Command síncrono     |      200ms |
| Command con PSP      |     1000ms |

---

# 22A. 🛡️ OPERATIONAL CONTROLS

---

## 22A.1 Rate Limiting

**Capas (orden de ejecución):**

```plaintext
1. Ingress    → per IP        (nginx/traefik, 100 rps default)
2. API layer  → per device    (X-Device-Id, 20 rps default)
3. API layer  → per store     (JWT scope, 500 rps default, tier-configurable)
4. API layer  → per command   (ej. authorize.payment.v1 → 5 rps/store)
```

**Retry storm protection:**

* Respuesta `429` incluye `Retry-After`.
* Cliente con ≥3 `429` consecutivos → backoff obligatorio (documentado en SDK).
* El bucket key incluye `command_type` → evita starvation cross-command.
* Retries server-side están prohibidos (ver 19A.2) → no amplifica tormentas.

**Implementación L1:**

* Token bucket in-process (middleware .NET).
* Estado compartido en Redis si corre multi-replica (ver 1.4 `k8s/platform/redis`).
* Métricas expuestas en `/metrics` (rate, rejections) — alimentan 22.1 SLIs.

---

## 22A.2 Feature Flags

**Alcance L1 (ligero, no tooling pesado):**

```plaintext
- Storage : tabla feature_flags (Postgres) + cache en memoria (TTL 60s)
- Scope   : global | per-store | per-environment
- A/B test: reservado L2 (no L1)
```

**Usos mandatorios:**

| Flag                         | Propósito                              |
|------------------------------|----------------------------------------|
| `kill_switch.{command_type}` | Bloquear un comando sin deploy         |
| `rollout.{feature}`          | Habilitar gradualmente por store       |
| `fallback.{dependency}`      | Forzar fallback (PSP, WA, edge→cloud)  |

**Reglas:**

* Toda feature nueva arranca tras un flag, default `OFF`.
* Flag retirado ≤2 releases tras alcanzar rollout 100% (evita flag graveyard).
* Lectura de flag es síncrona, no-bloqueante (cache local) — nunca en el
  hot path sin cache.
* Cambio de flag produce evento `feature_flag.changed.v1` (auditoría).

**Evolución:**

| Nivel | Capacidad                                                       |
|-------|-----------------------------------------------------------------|
| L1    | Rollout + kill-switch (este doc)                                |
| L2    | A/B testing con cohort determinístico por `visit_id`            |
| L3    | SaaS (OpenFeature / LaunchDarkly) solo si se justifica          |

---

# 22B. 💾 BACKUP & DISASTER RECOVERY

---

## 22B.1 Postgres — Backup Strategy

```plaintext
- Full snapshot     : diario 02:00 UTC (alineado con reconciliation CronJob)
- WAL archive       : continuo, object storage S3-compatible
- PITR window       : 7 días
- Retention         :
    daily   → 14 días
    weekly  → 8 semanas
    monthly → 12 meses
- Encryption        : at-rest (KMS) + in-transit (TLS)
- Cross-region copy : L2 (no obligatorio en L1)
```

---

## 22B.2 Restore Testing (OBLIGATORIO)

```plaintext
- Frecuencia : mensual
- Target     : entorno staging aislado
- Validación :
    1. schema integrity (migraciones aplicadas)
    2. row count vs snapshot metadata
    3. smoke test de comandos críticos (authorize.payment.v1, reserve.inventory.v1)
- Reporte    : dashboard DR + alert si falla
- Gate       : un restore fallido bloquea releases hasta remediación
```

---

## 22B.3 Objetivos SRE (RTO / RPO)

| Métrica | L1 target | Cómo se mide                                       |
|---------|-----------|----------------------------------------------------|
| RTO     | < 1h      | desde decisión de DR hasta `/health/ready` GREEN   |
| RPO     | < 15 min  | gap máximo entre WAL archive y storage remoto      |

---

## 22B.4 Runbook DR (mínimo)

```plaintext
1. Declarar incidente (sev1)
2. Cerrar writes críticos (kill_switch.* desde 22A.2)
3. Promover standby / restaurar snapshot + replay WAL
4. Validar integridad (22B.2)
5. Reabrir writes gradualmente (rollout flags)
6. Post-mortem obligatorio ≤5 días
```

---

## 22B.5 NATS — Event Backbone

```plaintext
- JetStream persistence habilitada
- Replica factor : 3 (in-cluster)
- Stream retention: 7 días
- Restore        : replay desde timestamp (RPO alineado con Postgres)
```

---

## 22B.6 Alcance explícitamente excluido (L1)

```plaintext
❌ Multi-region DR
❌ Active-active
❌ Backup de edge devices (offline queue local es source of truth)
```

Estos capítulos se abren en L2/L3 — no antes.

---

# 23. ❌ ANTI-PATTERNS (CRÍTICOS)

---

❌ microservices prematuros
❌ kafka en L1
❌ AI compleja
❌ infra multi-region
❌ saltarse contracts
❌ no implementar ledger
❌ ignorar SLOs
❌ no versionar eventos
❌ no definir error model
❌ coupling entre dominios
❌ falta de tests en flujos críticos
