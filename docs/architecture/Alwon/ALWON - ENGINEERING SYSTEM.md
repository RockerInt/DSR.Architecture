# 📘 ALWON ENGINEERING SYSTEM

## Azure DevOps + Git + CI/CD + Release Management

**Versión:** v1.0 (Deep Spec)
**Nivel:** Enterprise / DDD + CQRS + EDA

---

# 🧠 PRINCIPIOS FUNDAMENTALES

---

## Architecture-Driven Execution

Todo el trabajo se deriva de la arquitectura, no de features aisladas.

### Implicaciones

* Cada Use Case debe mapear a:
  * un **Bounded Context**
  * un **Aggregate**
  * un patrón CQRS (Command / Query / Event)
* No se permite trabajo “genérico” sin contexto arquitectónico

---

## Traceability End-to-End

Cada artefacto está conectado:

```text
Work Item (Use Case) → Branch → Commit → Pull Request → Pipeline → Deployment → Logs / Metrics
```

### Objetivo

* poder responder:

  > “¿Qué código causó este problema en producción?”

---

## Portabilidad (Anti Lock-in)

### Reglas

* Pipelines en YAML (no UI)
* Infra definida en código
* No dependencia fuerte de features propietarias

---

## Atomic Value Delivery

Cada Use Case debe cumplir:

| Criterio      | Obligatorio |
| ------------- | ----------- |
| Desplegable   | Sí          |
| Testeable     | Sí          |
| Observable    | Sí          |
| Independiente | Sí          |

---

## Observability by Design

Un Use Case no está completo si no incluye:

* logs estructurados
* métricas de negocio
* trazas distribuidas

---

# 🧬 1. AZURE BOARDS OPERATING MODEL

---

## 1.1 Configuración del Process

### Base

* Scrum → Inherited

### Tipo

#### Inherited Process

* Alwon Operating Model v1

### Justificación

Scrum permite:

* modelar trabajo técnico
* evitar rigidez de “User Story”

### 1.2 Jerarquía

```text
Epic (Domain Initiative)
  → Feature (Capability)
    → Use Case (Execution Unit)
      → Task (Technical Work)
```

---

## 1.3 Definición detallada

---

### 🟣 EPIC (Domain Initiative)

#### Representa:

* dominio completo o sistema transversal

#### Ejemplo:

* Inventory Intelligence

#### Contenido:

* objetivos estratégicos
* KPIs de negocio
* alcance de alto nivel

---

### 🟡 FEATURE (Capability)

#### Representa:

* capacidad funcional dentro del dominio

#### Ejemplo:

* Real-time stock tracking

#### Regla:

Debe ser divisible en Use Cases

---

### 🔵 USE CASE (Core Unit)

#### Representa:

unidad mínima de valor

#### Debe incluir:

* input
* procesamiento
* output
* efecto observable

---

#### Ejemplo real:

```text
[StockTracking] - ProcessStockEvent - UpdateInventory
```

---

### ⚙️ TASK

#### Representa:

trabajo técnico específico

#### Ejemplos:

* implementar handler
* configurar cola
* crear índice DB

---

### 🔴 BUG

#### Clasificación obligatoria:

* Functional
* Performance
* Security
* Data Integrity

---

### 🚧 IMPEDIMENT

#### Representa:

bloqueo que impide ejecución

---

#### Ejemplos:

* servicio externo caído
* limitación de infraestructura
* deuda técnica crítica

---

#### Reglas:

* prioridad máxima
* visible en board
* bloquea Use Cases

---

## 1.4 Campos Custom (Profundidad)

| Campo | Ejemplo |
| --- | --- |
| Domain | Inventory |
| BoundedContext | StockTracking |
| Aggregate | Product |
| UseCaseType | Command / Query / Event |
| ExecutionMode | Sync / Async |
| DataSensitivity | Sensitive |
| InfraImpact | High |
| DeploymentUnit | Service |
| ObservabilityRequired | Yes |
| ReleaseTarget | v0.3.0 |

---

### Domain

Define el macro dominio

---

### Bounded Context

Define límite del modelo

---

### Aggregate

Define entidad principal de consistencia

---

### UseCaseType

| Tipo         | Descripción         |
| ------------ | ------------------- |
| Command      | modifica estado     |
| Query        | lectura             |
| EventHandler | consume evento      |
| Integration  | integración externa |

---

### ExecutionMode

| Tipo   | Uso               |
| ------ | ----------------- |
| Sync   | request/response  |
| Async  | cola              |
| Stream | eventos continuos |

---

### InfraImpact

Impacto en infraestructura

---

### DataSensitivity

* None
* Internal
* Sensitive

---

### ReleaseTarget

Versión destino del Use Case

## Campos EDA

| Campo | Ejemplo |
| --- | --- |
| EventType | DomainEvent |
| EventName | StockUpdatedEvent |

---

## 1.5 Workflow detallado

```text
Draft 
  → Design 
    → Ready 
      → In Progress (Doing / Done) 
        → Review (Doing / Done) 
          → Validated (Doing / Done) 
            → Approval (Doing / Done) 
              → Deployed
```

---

### Draft

Idea inicial sin validación

---

### Design

* arquitectura definida
* dependencias identificadas

---

### Ready

* todos los campos completos
* sin impediments

---

### In Progress

* en desarrollo activo

---

### In Review

* Doing: All Auto Test, PR abierto dev branch
* Done: PR aprobado, Develop Enviroment Deployed

---

### Validation

* Doing: Manual Dev Test
* Done: PR abierto a stage branch

---

### Approval

* Doing: Stage Enviroment Deployed, Validación en Stage del Release Candidate
* Done: PR abierto a main branch

---

### Deployed

* Production Enviroment Deployed

---

### Reglas

#### Ready

* Domain definido
* Bounded Context definido
* Tipo CQRS definido

#### Validation

* Tests OK
* Observabilidad definida

#### Deployed

* Pipeline ejecutado
* Métricas activas

## 1.6 Naming Convention

### Epic

```text
[DOMAIN] - Initiative
```

### Feature

```text
[CAPABILITY] - Description
```

### Use Case

```text
[BC] - Action - Outcome
```

### Task

```text
[Layer] - Action
```

## 1.7 Board

### Columns

```text
    Draft | Design | Ready | In Progress | Review | Validation | Approval | Deployed
```

### Swimlanes

```text
Critical | Standard | Infra
```

## 1.8 Governance

* No Task sin Use Case
* No Use Case sin arquitectura definida
* No Use Case sin Domain/BC
* Todo PR referencia Work Item
* Impediments bloquean progreso
* No Deploy sin Release

---

# 🌿 2. GIT MANAGEMENT (DETALLADO)

---

## 2.1 Estrategia Git Flow

---

### main

* producción
* solo merges desde release/hotfix

---

### develop

* integración continua

---

### feature/*

* desarrollo por Use Case

---

### release/*

* snapshot estable

---

### bugfix/*

* correcciones en develop o en stage

---

### hotfix/*

* correcciones urgentes (prod)

---

## 2.2 Convenciones

---

### Branch

```text
<type>/{mintype}{workitem-id}-{name}
```

Ejemplo:

```text
feature/UC-142-stock-event
bugfix/BG-150-stock-event-error
hotfix/HF-001-critical-bug
```

---

### Commits

```text
<type>(scope) [<mintype>-XXX]: description
```

Ejemplo:

```text
feat(stock) [UC-142]: process stock event
fix(stock) [BG-150]: handle null reference
```

---

### Reglas

* commits pequeños
* descriptivos
* vinculados a Use Case
* 1 branch = 1 Use Case
* main protegido

---

# 🔁 3. PULL REQUESTS (DEEP)

---

## 3.1 Propósito

* control de calidad
* revisión técnica
* validación de arquitectura

---

## 3.2 Reglas estrictas

* 1 PR = 1 Use Case
* obligatorio:

  * link a Work Item
  * CI passing

---

## 3.3 Template

```text
Use Case:
Changes:
Type:
Impact:
Checklist:
  - tests
  - logs
  - metrics
  - security
```

---

## 3.4 Code Review

Debe validar:

* alineación con arquitectura
* naming correcto
* performance
* seguridad

---

# 🌍 4. ENVIRONMENTS & PROMOTION

---

## 4.1 Entornos

| Entorno    | Propósito         |
| ---------- | ----------------- |
| Develop    | integración       |
| Stage      | release candidate |
| Production | sistema real      |

---

## 4.2 Flujo

```text
feature → develop → release → stage → main → production
```

---

## 4.3 Reglas críticas

* Develop puede estar inestable
* Stage SIEMPRE es estable
* Production SIEMPRE versionada

---

## 4.4 Release PR

Branch de release:

```text
release/v0.3.0
```

Representa:

* conjunto coherente de Use Cases

---

## 4.5 Promoción

### Develop → Stage

* PR de release

### Stage → Production

* PR final
* aprobación manual

---

# 🧠 5. RELEASE MANAGEMENT

---

## 5.1 Selección

Basada en:

```text
ReleaseTarget
```

---

## 5.2 Versionado

Semantic Versioning:

```text
vMAJOR.MINOR.PATCH
```

---

## 5.3 Release Branch

```text
release/v0.3.0
```

---

## 5.4 Promoción

* PR → Stage
* validación
* PR → Production

---

# 🧾 6. RELEASE NOTES

---

## Generación

Automática desde:

* Use Cases
* Bugs

---

## Estructura

```text
Features
Improvements
Fixes
Technical
```

---

## Regla

* cada Use Case debe tener descripción clara

---

# 🚧 7. IMPEDIMENT MANAGEMENT

## 7.1 Uso

Se crea cuando:

* bloqueos técnicos
* dependencias externas
* problemas de arquitectura
 
## 7.2 Relación

```text
Impediment → bloquea → Use Case
```

## 7.3 Campos

| Campo | Ejemplo |
| --- | --- |
| Type | Infra |
| Severity | Critical |
| Domains Affected | Inventory |

# ⚙️ 8. CI/CD (DEEP)

---

## 8.1 CI

Trigger:

* PR
* push develop

Incluye:

* build
* unit tests
* static analysis

---

## 8.2 CD

---

### Stage

* deploy automático
* integration tests
* smoke tests

---

### Production

* aprobación manual
* health checks
* rollback automático

---

## 8.3 Quality Gates

* cobertura tests
* sin errores críticos
* sin impediments

---

# 📊 9. OBSERVABILITY

---

## Obligatorio por Use Case

* logs estructurados
* métricas
* tracing

---

## KPIs

* latency
* error rate
* throughput

---

# 🔗 9. TRAZABILIDAD

---

```text
Use Case → Branch → Commit → PR → Pipeline → Deployment
```

---

# 🔐 10. SECURITY

---

* secrets fuera del repo
* escaneo de código
* RBAC

---

# 💸 11. FINOPS

---

* límites de gasto
* alertas
* revisión mensual

---

# 📚 12. GLOSARIO

---

**Use Case:** unidad mínima ejecutable

**Bounded Context:** límite del dominio

**Aggregate:** entidad de consistencia

**Command:** modifica estado

**Query:** lectura

**Event:** hecho ocurrido

**Impediment:** bloqueo crítico

**Release:** conjunto versionado
