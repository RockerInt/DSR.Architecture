# ALWON — SCRUM EXECUTION PACK

## Nivel: Production Execution (Teams-ready)

---

# 1. 🧭 MODELO OPERATIVO (CLARO Y NO NEGOCIABLE)

---

## Sprint

* Duración: **1 semanas**
* Output esperado:

  * incrementos deployables
  * al menos **1 vertical slice funcional por sprint (ideal)**

---

## Definition of Ready (DoR)

Una historia SOLO entra a sprint si:

* ✔ Tiene Use Case claro (no tarea técnica suelta)
* ✔ Tiene contrato (API/evento definido)
* ✔ Tiene criterio de aceptación
* ✔ Tiene impacto en negocio o sistema

---

## Definition of Done (DoD)

Una historia está DONE solo si:

* ✔ Código en main
* ✔ Deployado en staging (mínimo)
* ✔ Tests (unit + integration)
* ✔ Logs + métricas + tracing
* ✔ Feature flag (si aplica)
* ✔ Documentación mínima

👉 Si no cumple esto → NO está hecha

---

# 2. 🧱 ESTRUCTURA JIRA (REAL)

---

## Jerarquía

```plaintext
EPIC
 └── FEATURE
      └── STORY (Use Case)
           └── TASKS (técnicos)
```

---

## Ejemplo real

---

### EPIC: Commerce Core

#### FEATURE: Payment Processing

##### STORY: UC3.2.1 — Authorize Payment

**Acceptance Criteria**

* Dado un `visit_id`
* Cuando se ejecuta `authorize`
* Entonces:

  * se llama PSP
  * se guarda estado AUTHORIZED
  * se emite evento `payment.authorized`
  * se registra en ledger

---

## TASKS

* implementar command handler
* integrar PSP mock
* persistencia DB
* emitir evento
* tests

---

# 3. 👥 SQUAD STRUCTURE (OPTIMIZADO)

---

## Squad 1 — Platform Core

* Core API
* Command pipeline
* Outbox
* Event backbone

---

## Squad 2 — Commerce

* Cart
* Payment
* Ledger
* Checkout

---

## Squad 3 — Inventory

* Inventory
* Reservation
* OOS

---

## Squad 4 — Edge

* Edge runtime
* Sync
* Offline

---

## Squad 5 — Platform / SRE

* Infra
* CI/CD
* Observability
* Security

---

👉 Cada squad tiene ownership claro → evita caos

---

# 4. 📅 ROADMAP 30-60-90 (REALISTA)

---

# 🟢 DÍAS 0–30 → FOUNDATION + CORE

---

## Objetivo

Sistema desplegable + command pipeline funcional

---

## Entregables

* Infra (Terraform + K8s)
* CI/CD funcionando
* Core API base
* `/commands` endpoint
* NATS operativo
* Observabilidad base

---

## Resultado

👉 sistema vivo (aunque sin negocio completo)

---

# 🟡 DÍAS 30–60 → MONETIZACIÓN (CRÍTICO)

---

## Objetivo

Flujo completo de compra

---

## Entregables

* Cart completo
* Payment (PSP mock → real)
* Ledger
* Checkout flow end-to-end
* WhatsApp receipt

---

## Resultado

👉 **primer flujo productivo real**

---

# 🔵 DÍAS 60–90 → OPERABILIDAD REAL

---

## Objetivo

Sistema robusto

---

## Entregables

* Inventory + reservation
* OOS detection
* Edge sync básico
* Retry + DLQ + circuit breaker
* Rate limiting
* DR + backup

---

## Resultado

👉 sistema listo para producción real

---

# 5. 📊 ESTIMACIÓN (STORY POINTS)

---

## Escala

| Tipo | Points |
| ---- | ------ |
| XS   | 1      |
| S    | 2      |
| M    | 3      |
| L    | 5      |
| XL   | 8      |

---

## Ejemplos

| Story                 | Points |
| --------------------- | ------ |
| Add item to cart      | 3      |
| Payment authorize     | 5      |
| Outbox implementation | 8      |
| Checkout E2E          | 8      |

---

## Velocidad esperada

* equipo senior: **25–40 pts / sprint / squad**

---

# 6. 🧪 TESTING STRATEGY (INTEGRADA EN SCRUM)

---

## Obligatorio por historia

* Unit tests → dominio
* Integration → DB + messaging
* Contract tests → eventos
* E2E → flujos críticos

---

## Gate

👉 si no hay tests → no entra a Done

---

# 7. 🔁 RELEASE STRATEGY

---

## L1

* deploy continuo
* feature flags
* rollback automático

---

## Flujo

```plaintext
dev → staging → prod
```

---

## Regla

👉 cada sprint debe ser deployable

---

# 8. 🚨 RIESGOS Y CÓMO EVITARLOS

---

## ❌ Riesgo 1 — historias técnicas sin valor

👉 Solución: siempre Use Case

---

## ❌ Riesgo 2 — romper arquitectura

👉 Solución: PR review + arquitectura como guardrail

---

## ❌ Riesgo 3 — retrasar vertical slice

👉 Solución: priorizar EPIC 3 (Commerce)

---

## ❌ Riesgo 4 — sobreingeniería

👉 Solución: seguir blueprint L1 (estricto)

---

# 9. 🧠 PRINCIPIO CLAVE (EL MÁS IMPORTANTE)

---

> Cada sprint debe acercarte a esto:

👉 **“puedo ejecutar un checkout completo en producción”**

---

# 10. 🎯 PRIMER SPRINT (ULTRA CONCRETO)

---

## Sprint 1

### Stories

* UC1.1.1 — Terraform cluster
* UC1.2.1 — CI build pipeline
* UC2.1.1 — `/commands` endpoint
* UC2.2.1 — Event contract
* UC1.3.1 — Prometheus + Grafana

---

## Resultado esperado

👉 API viva + infra lista

---

# 11. 🚀 SEGUNDO SPRINT (CRÍTICO)

---

## Sprint 2

* Command pipeline completo
* Outbox básico
* Primer command real (create cart)
* Persistencia DB

---

## Resultado

👉 sistema que guarda estado + emite eventos

---

# 🔥 CONCLUSIÓN

---

Esto ya no es planificación…

👉 esto es **máquina de ejecución**.

---

## 🧠 Insight final

El éxito aquí no depende de:

* arquitectura (ya está)
* tecnología (ya está)

depende de:

> **ejecutar vertical slices sin desviarse**
