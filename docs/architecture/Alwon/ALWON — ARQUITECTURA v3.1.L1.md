# ALWON — ARQUITECTURA v3.1.L1

## Production Grade Full Specification (Wave 1 — Foundation)

---

# 0. 🎯 PROPÓSITO (REDEFINIDO CORRECTAMENTE)

---

> Este documento traduce el Blueprint en un sistema ejecutable que:

* cumple los principios no negociables 
* implementa Wave 1 completamente
* define contratos, ownership y despliegue
* evita ambigüedad de implementación

---

# 1. 🧠 ALINEACIÓN ESTRICTA CON PRINCIPIOS NO NEGOCIABLES

---

| Principio Blueprint | Implementación en v3.1.L1    |
| ------------------- | ---------------------------- |
| Event-driven        | Event backbone mínimo (NATS) |
| Source of truth     | Store por dominio            |
| Edge + Cloud        | Edge runtime obligatorio     |
| Contract-first      | JSON schemas versionados     |
| Resilience          | Offline-first + fallback     |
| Privacy             | Data mínima + audit logs     |
| Cost-aware          | Inferencia adaptativa        |

---

# 2. 🧱 ESTRUCTURA DDD + CLEAN + HEXAGONAL (OBLIGATORIA)

---

## 2.1 Estructura por dominio

```plaintext
Domain/
Application/
Infrastructure/
API/
Contracts/
```

---

## 2.2 Convenciones DSR.Architecture

* Specification pattern (queries)
* Unit of Work (per request)
* Domain Events internos
* Compiled queries (performance)
* Pipeline behaviors:

  * Validation
  * Idempotency
  * Logging
  * Observability

---

## 2.3 Aggregate Root global

👉 `Visit`

---

# 3. 🧠 CORE OS (FULL PRODUCTION SPEC)

---

## ⚠️ Ajuste crítico vs versión anterior

El Blueprint exige:

> Event Engine + Command Bus + State + Rules + Orchestration 

---

## IMPLEMENTACIÓN L1 (CORRECTA)

---

### Servicios internos (NO eliminados, sino colapsados)

| Engine        | Implementación L1        |
| ------------- | ------------------------ |
| Event Engine  | integrado (NATS adapter) |
| Command Bus   | interno (in-process)     |
| State Engine  | DB + Session Manager     |
| Rules Engine  | evaluador simple         |
| Orchestration | workflows hardcoded      |
| Policy Engine | reglas básicas           |

---

## Stores

* session_store
* command_log
* rule_store

---

## Eventos

```json
command.requested
command.executed
rule.evaluated
session.opened
session.closed
```

---

## APIs

```plaintext
POST /commands
GET /sessions/{id}
POST /orchestrations/{workflow}
```

---

## Deploy

* Cloud (K8s)
* Edge replica parcial (rules subset)

---

# 4. 💰 COMMERCE & TRANSACTION OS (PRODUCTION L1)

---

## Servicios completos (MANDATORIOS por Blueprint)

---

### 4.1 Cart Engine

* Aggregate: Cart
* Consistency: per visit_id
* Store: carts, cart_items

---

### 4.2 Checkout Orchestrator

✔ requerido en Wave 1 

* Mode selection:

  * kiosk
  * assisted

---

### 4.3 Pricing Engine (L1 mínimo)

* lectura desde ERP-lite
* sin optimización

---

### 4.4 Payment Orchestrator (CRÍTICO)

✔ multi-PSP ready (aunque uses 1)

---

### 4.5 Idempotency Engine

* key: command_id
* scope: payment + checkout

---

### 4.6 Financial Ledger (MANDATORIO)

✔ incluso en L1 según blueprint 

---

### 4.7 Reconciliation Engine (L1-lite)

✔ requerido por blueprint

---

## Stores

* cart_store
* payment_store
* ledger_db
* reconciliation_db

---

## Eventos

```json
cart.item_added
checkout.mode_selected
payment.auth_requested
payment.auth_approved
payment.captured
recon.delta_found
receipt.sent
```

---

## APIs

```plaintext
GET /carts/{visit_id}
POST /payments/authorize
POST /payments/capture
POST /checkout/validate-exit
GET /reconciliation/daily
```

---

# 5. 📦 INVENTORY OS (PRODUCTION L1)

---

## Servicios (Blueprint-compliant)

---

### RT Inventory Engine

* actualización en tiempo real

---

### Inventory Ledger

✔ obligatorio (auditabilidad)

---

### Reservation Engine (L1 mínimo)

✔ requerido por Blueprint (aunque simple)

---

### OOS Detection

✔ requerido Wave 1

---

## Stores

* inventory_position
* movement_ledger
* reservation_store

---

## Eventos

```json
inventory.reserved
inventory.released
stock.delta
shelf.oos
```

---

# 6. 🚚 SUPPLY CHAIN OS (L1 CORRECTO)

---

## IMPORTANTE

Blueprint incluye Supply desde inicio (aunque básico) 

---

## Servicios

* Replenishment (manual assistido)
* PO Engine (simple)
* Receiving (manual)

---

## Eventos

```json
reorder.suggested
po.created
receiving.discrepancy
```

---

# 7. 👁️ PERCEPTION & AI OS (EDGE-FIRST REAL)

---

## Servicios obligatorios

* Sensor Abstraction ✔
* Camera Ingestion ✔
* Tracking ✔
* Pick/Put ✔
* Confidence ✔
* Evidence ✔

---

## NO implementado (pero contract-ready)

* MLOps
* Model Registry

---

## Eventos

```json
cv.pick
cv.put
zone.entry
confidence.low
evidence.created
```

---

## Deploy

* Edge (primary)
* Cloud (control plane)

---

# 8. 🛡️ LP & RISK OS (PRODUCTION L1)

---

## Servicios

* LP Rules Engine
* Incident Engine
* Exit Validation

---

## Stores

* incident_store
* risk_store

---

## Eventos

```json
lp.incident.open
lp.review.required
exit.validation.failed
```

---

# 9. 📲 EXPERIENCE OS

---

## Servicios

* WhatsApp Engine ✔ (MANDATORY) 
* Messaging Orchestrator
* Kiosko UX

---

## Stores

* conversation_store
* consent_store

---

## APIs

```plaintext
POST /wa/open
POST /wa/send-receipt
```

---

# 10. 🧾 ERP-lite & MASTER DATA

---

## Servicios

* Catalog
* Pricing
* Store Config

---

## Eventos

```json
sku.updated
price.changed
store.config.changed
```

---

# 11. 🧠 DATA & INTELLIGENCE OS (L1 REAL)

---

## IMPLEMENTACIÓN

* ODS (Postgres)
* dashboards operativos

---

## NO

* lakehouse
* feature store

---

# 12. 🏗️ PLATFORM, SECURITY & OPS OS

---

## Servicios

* API Gateway
* Device Registry
* Observability
* CI/CD

---

## Stack

* Kubernetes
* Terraform
* GitHub Actions
* Prometheus + Grafana

---

## Eventos

```json
device.provisioned
deployment.completed
alert.triggered
```

---

# 13. ⚡ EVENT BACKBONE (STRICT BLUEPRINT)

---

## Implementación

* NATS

---

## Garantías

* at-least-once
* ordering por visit_id
* idempotencia obligatoria

---

# 14. 🔁 SECUENCIAS CRÍTICAS (FULL ALIGNMENT)

---

## Compra

✔ EXACTAMENTE blueprint-compliant 

---

## OOS → Reorder → PO

✔ implementado parcialmente

---

## LP

✔ implementado

---

## Offline replay

✔ obligatorio

---

# 15. 📊 MATRIZ BUILD / LATER / INTEGRATE

---

## Build (Wave 1)

* Core OS ✔
* Cart ✔
* Payment ✔
* Ledger ✔
* Event Backbone ✔
* Inventory ✔
* WhatsApp ✔

---

## Later

* Forecasting
* Optimization
* ML

---

## Integrate

* PSP
* Fiscal
* Messaging providers

---

# 16. 👥 SQUAD ALIGNMENT (EXACTO)

---

| Squad         | Scope              |
| ------------- | ------------------ |
| Platform Core | Event + Core OS    |
| Commerce      | Cart + Payment     |
| Inventory     | Inventory + Supply |
| Edge/AI       | Edge runtime       |
| Experience    | WA + kiosko        |
| Risk          | LP                 |
| Data          | analytics          |
| SRE           | infra              |

---

# 17. 🚀 DEPLOYMENT MODEL

---

## Cloud

* Kubernetes (DO initial)
* PostgreSQL managed

---

## Edge

* Docker runtime
* offline-first

---

## Multi-cloud ready

* Terraform modules
* no vendor lock-in

---

# 18. 🧪 GATES (CRÍTICOS)

---

Antes de producción:

✔ event schema
✔ visit_id definido
✔ PSP listo
✔ fallback definido
✔ dashboards

---

# 19. 📏 MÉTRICAS (STRICT BLUEPRINT)

---

| Métrica         | Target |
| --------------- | ------ |
| Checkout        | < 50s  |
| Payment success | ≥ 90%  |
| OOS latency     | < 90s  |
| Reconciliation  | 0 diff |
| Edge continuity | 100%   |
