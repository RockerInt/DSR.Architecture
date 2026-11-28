# 🚀 **ALWON — SCRUM PLAN (v3.1.L1)**

## Production Execution System

---

# 0. 🧠 PRINCIPIO FUNDACIONAL (NO NEGOCIABLE)

> **NO construimos features. Construimos decisiones económicas ejecutables.**

Cada Use Case debe mapear a:

```text
Evento → Estado → Decisión → Acción → Impacto en Profit
```

👉 Esto viene directo del core del sistema Alwon 

---

# 1. 🎯 OBJETIVO DEL PLAN

## Objetivo real

Construir en L1:

```text
Sistema operativo de retail capaz de:

✔ procesar eventos físicos
✔ ejecutar decisiones económicas
✔ completar una transacción end-to-end
✔ mantener inventario consistente
✔ ser observable, resiliente y desplegable
```

👉 No MVP. Sistema mínimo **production-grade** 

---

# 2. 🧬 MODELO OPERATIVO SCRUM (REFINADO)

## Sprint

* Duración: **1 semana**
* Output obligatorio:

```text
✔ 1–3 Use Cases deployables
✔ 1 vertical slice funcional (ideal)
✔ impacto medible (técnico o negocio)
```

---

## Definition of Ready

Un Use Case entra SOLO si:

```text
✔ Bounded Context definido
✔ Aggregate definido
✔ Tipo (Command / Event / Query)
✔ Evento(s) esperado(s)
✔ Estado(s) impactado(s)
✔ Métrica afectada (profit driver)
✔ contrato (API/event/schema)
✔ sin impediments activos
```

👉 Derivado del modelo Architecture-Driven Execution 

---

## Definition of Done

```text
✔ Código mergeado (main)
✔ Deploy en Stage
✔ Pipeline verde
✔ Eventos emitidos correctamente
✔ Idempotency validada
✔ Logs + metrics + tracing
✔ Dashboard visible
✔ Test coverage (unit + integration + contract)
✔ Sin errores en SLO
```

👉 “Si no es observable, no existe”

---

# 3. 🧱 ESTRUCTURA DE TRABAJO (CRÍTICA)

## Jerarquía oficial

```text
EPIC (Domain Initiative)
  → FEATURE (Capability)
    → USE CASE (Execution Unit)
      → TASKS (Technical)
```

---

## Regla de oro

```text
NO Task sin Use Case
NO Use Case sin arquitectura
NO código sin evento
```

---

## Tipos de Use Case

| Tipo         | Descripción     |
| ------------ | --------------- |
| Command      | modifica estado |
| EventHandler | consume evento  |
| Query        | lectura         |
| Integration  | externo         |

---

## Ejemplo REAL

```text
[Cart] - AddItem - UpdateCartState
```

* Input → cv.pick
* Output → cart.updated
* Impacto → Revenue + Inventory Accuracy

---

# 4. 🧭 SWIMLANES

## 🔴 Critical

* Bloquea sistema o flujo de dinero
* Ej:

```text
payment failure
event loss
inventory inconsistency
```

👉 SLA: inmediato

---

## 🟡 Standard

* Desarrollo normal
* Use Cases productivos

---

## ⚙️ Infra

* CI/CD
* observabilidad
* seguridad
* performance

---

## Regla clave

```text
Critical > Infra > Standard
```

---

# 5. 🧠 DOMINIOS → EPICS (MAPEO EXACTO)

Basado en arquitectura L1 

---

## EPIC 1 — Platform Core

* Event Backbone
* Command Pipeline
* Outbox
* Idempotency

---

## EPIC 2 — Commerce OS

* Cart
* Checkout
* Payment
* Ledger

---

## EPIC 3 — Inventory OS

* Stock
* Reservation
* OOS

---

## EPIC 4 — Edge / Perception

* CV events
* Tracking
* Pick/Put

---

## EPIC 5 — Experience OS

* WhatsApp
* Receipt
* Kiosko

---

## EPIC 6 — LP & Risk

* Risk scoring
* Incident
* Exit validation

---

## EPIC 7 — Platform / SRE

* Infra
* Observability
* Security

---

# 6. 🧩 FEATURES → CAPABILIDADES CLAVE

Ejemplo (Commerce):

```text
Feature: Payment Processing
Feature: Checkout Flow
Feature: Ledger Tracking
```

---

# 7. ⚙️ USE CASE DESIGN (NIVEL CTO)

## Template obligatorio

```yaml
Name: [BC] - Action - Outcome

Input:
  - event / request

Processing:
  - reglas
  - estado
  - decisiones

Output:
  - events

State Impact:
  - qué cambia

Profit Impact:
  - revenue / shrink / oos / cost

Observability:
  - logs
  - metrics
  - traces
```

---

## Ejemplo real

```text
[Payment] - Authorize - CaptureIntent

Input:
  checkout.started

Output:
  payment.authorized

Impact:
  revenue ↑
```

---

# 8. 🔁 WORKFLOW REAL (AZURE DEVOPS)

```text
Draft → Design → Ready → In Progress → Review → Validation → Approval → Deployed
```

👉 Definido en Engineering System 

---

## Integración con environments

```text
Develop → Stage → Production
```

---

## Reglas críticas

* Develop puede romper
* Stage SIEMPRE estable
* Prod SIEMPRE versionado

---

# 9. 🔗 TRACEABILITY (MANDATORIO)

```text
Use Case → Branch → Commit → PR → Pipeline → Deploy → Logs
```

👉 Full traceability requerida 

---

# 10. 🧪 TEST STRATEGY (NO OPCIONAL)

Por Use Case:

```text
✔ Unit (domain)
✔ Integration (DB + messaging)
✔ Contract (events)
✔ E2E (flujo)
```

---

# 11. 📊 SPRINT CAPACITY

## Por squad

```text
25–40 story points / sprint
```

---

## Distribución recomendada

```text
70% negocio (Use Cases)
20% infra
10% deuda técnica
```

---

# 12. 🧱 ROADMAP EJECUTABLE (REFINADO)

---

## 🟢 FASE 1 (0–30 días) — FOUNDATION

### Objetivo

Sistema vivo + command pipeline

---

### Entregables

* Infra (Terraform + K8s)
* Event Backbone (NATS)
* `/commands`
* Outbox
* Observability

---

### Resultado

```text
Sistema puede recibir eventos y persistir estado
```

---

## 🟡 FASE 2 (30–60 días) — MONETIZACIÓN

### Objetivo

Flujo completo de compra

---

### Entregables

* Cart
* Payment
* Checkout
* Ledger
* Receipt

---

### Resultado

```text
Checkout end-to-end funcional
```

---

## 🔵 FASE 3 (60–90 días) — OPERABILIDAD

### Objetivo

Sistema real

---

### Entregables

* Inventory
* OOS
* Edge sync
* Retry / DLQ
* Rate limiting

---

### Resultado

```text
Sistema listo para producción real
```

---

# 13. 🧠 SQUAD DESIGN (OPTIMIZADO)

| Squad         | Scope              |
| ------------- | ------------------ |
| Platform Core | Event + Core OS    |
| Commerce      | Cart + Payment     |
| Inventory     | Inventory + Supply |
| Edge          | Edge runtime       |
| Experience    | WA + kiosko        |
| Risk          | LP                 |
| SRE           | Infra              |

---

👉 Alineado con arquitectura real 

---

# 14. 🚨 IMPEDIMENT MANAGEMENT (CRÍTICO)

## Definición

```text
Bloqueo que impide avanzar un Use Case
```

---

## Reglas

* Prioridad máxima
* Visible en board
* Debe resolverse antes de continuar

---

## Ejemplos

```text
PSP no disponible
Infra no lista
Schema no definido
```

---

# 15. ⚠️ ANTI-PATTERNS (PROHIBIDOS)

❌ Features sin impacto

❌ Tasks sin Use Case

❌ Event sin contrato

❌ Código sin observabilidad

❌ Overengineering L1

❌ Cross-aggregate writes

---

# 16. 🧠 PRINCIPIO MÁS IMPORTANTE

> Cada sprint debe acercarte a esto:

```text
“puedo ejecutar un checkout completo en producción”
```
