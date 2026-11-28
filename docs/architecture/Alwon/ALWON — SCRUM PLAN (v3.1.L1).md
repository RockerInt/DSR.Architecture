# ALWON — SCRUM PLAN (v3.1.L1)

## Estructura: Epic → Feature → Use Case (Production-ready)

---

# 🧱 EPIC 1 — PLATFORM FOUNDATION (BOOTSTRAP)

👉 Objetivo: sistema deployable, observable y gobernado

---

## Feature 1.1 — Infraestructura base

### Use Cases

* UC1.1.1 — Provisionar cluster Kubernetes (Terraform)
* UC1.1.2 — Provisionar PostgreSQL + storage
* UC1.1.3 — Desplegar NATS (event backbone)
* UC1.1.4 — Configurar namespaces + networking
* UC1.1.5 — Configurar secrets management

👉 ✔ Valor: entorno productivo listo

---

## Feature 1.2 — CI/CD

### Use Cases

* UC1.2.1 — Pipeline build + test (.NET)
* UC1.2.2 — Pipeline docker + push (GHCR)
* UC1.2.3 — Pipeline deploy (kubectl / ArgoCD opcional)
* UC1.2.4 — Pipeline Terraform apply

👉 ✔ Valor: delivery continuo

---

## Feature 1.3 — Observabilidad base

### Use Cases

* UC1.3.1 — Deploy Prometheus + Grafana
* UC1.3.2 — Logging estructurado (Loki)
* UC1.3.3 — OpenTelemetry tracing
* UC1.3.4 — Dashboard inicial (latency + errors)

👉 ✔ Valor: sistema operable

---

# 🧠 EPIC 2 — CORE PLATFORM (DSR + COMMAND MODEL)

👉 Objetivo: backbone lógico del sistema

---

## Feature 2.1 — Command Pipeline

### Use Cases

* UC2.1.1 — Implementar `/commands` endpoint
* UC2.1.2 — Implementar Command Contract
* UC2.1.3 — ValidationBehavior
* UC2.1.4 — IdempotencyBehavior
* UC2.1.5 — TransactionBehavior

👉 ✔ Valor: escritura consistente

---

## Feature 2.2 — Event System

### Use Cases

* UC2.2.1 — Event contract + schema
* UC2.2.2 — Integración NATS publisher
* UC2.2.3 — Subscriber base
* UC2.2.4 — Correlation (trace_id, visit_id)

👉 ✔ Valor: comunicación desacoplada

---

## Feature 2.3 — Outbox Pattern

### Use Cases

* UC2.3.1 — Tabla outbox_event
* UC2.3.2 — Persistencia en TX
* UC2.3.3 — Dispatcher background service
* UC2.3.4 — Retry + DLQ

👉 ✔ Valor: EDA confiable

---

# 💰 EPIC 3 — COMMERCE (CORE BUSINESS)

👉 Objetivo: flujo monetizable

---

## Feature 3.1 — Cart

### Use Cases

* UC3.1.1 — Crear cart (visit_id)
* UC3.1.2 — Add item
* UC3.1.3 — Remove item
* UC3.1.4 — Calcular total

👉 ✔ Valor: carrito funcional

---

## Feature 3.2 — Payment

### Use Cases

* UC3.2.1 — Authorize payment (PSP mock)
* UC3.2.2 — Capture payment
* UC3.2.3 — Manejo de errores PSP
* UC3.2.4 — State machine payment

👉 ✔ Valor: pagos reales

---

## Feature 3.3 — Ledger

### Use Cases

* UC3.3.1 — Registrar transacciones
* UC3.3.2 — Validar consistencia
* UC3.3.3 — Query ledger

👉 ✔ Valor: integridad financiera

---

## Feature 3.4 — Checkout Flow (VERTICAL SLICE CRÍTICO)

### Use Cases

* UC3.4.1 — Validar salida (`validate-exit`)
* UC3.4.2 — Ejecutar flujo completo:

  * cart → payment → ledger → receipt
* UC3.4.3 — Emitir eventos completos

👉 ✔ Valor: **flujo end-to-end a producción**

---

# 📦 EPIC 4 — INVENTORY

---

## Feature 4.1 — Inventory Core

### Use Cases

* UC4.1.1 — Obtener stock
* UC4.1.2 — Actualizar stock (delta)
* UC4.1.3 — Persistir movimientos

---

## Feature 4.2 — Reservation

### Use Cases

* UC4.2.1 — Reservar inventario
* UC4.2.2 — Liberar inventario
* UC4.2.3 — Manejo de conflictos

---

## Feature 4.3 — OOS Detection

### Use Cases

* UC4.3.1 — Detectar out-of-stock
* UC4.3.2 — Emitir evento

👉 ✔ Valor: control real de stock

---

# 📲 EPIC 5 — EXPERIENCE

---

## Feature 5.1 — WhatsApp

### Use Cases

* UC5.1.1 — Enviar receipt
* UC5.1.2 — Manejar errores
* UC5.1.3 — Retry async

---

## Feature 5.2 — Kiosko fallback

### Use Cases

* UC5.2.1 — Simulación de checkout UI
* UC5.2.2 — fallback manual

👉 ✔ Valor: interacción usuario real

---

# 📡 EPIC 6 — EDGE RUNTIME

---

## Feature 6.1 — Edge ingestion

### Use Cases

* UC6.1.1 — Capturar eventos pick/put
* UC6.1.2 — Persistir local (SQLite)

---

## Feature 6.2 — Sync Agent

### Use Cases

* UC6.2.1 — Queue offline
* UC6.2.2 — Replay ordenado
* UC6.2.3 — Idempotency en sync

👉 ✔ Valor: resiliencia offline

---

# 🛡️ EPIC 7 — LP & RISK

---

## Feature 7.1 — Incident Detection

### Use Cases

* UC7.1.1 — Crear incidente
* UC7.1.2 — Asociar evidencia
* UC7.1.3 — Emitir evento

👉 ✔ Valor: control operativo

---

# 🧠 EPIC 8 — SRE / OPERABILITY

---

## Feature 8.1 — Error Handling

### Use Cases

* UC8.1.1 — Retry policies
* UC8.1.2 — DLQ handling
* UC8.1.3 — Circuit breaker PSP

---

## Feature 8.2 — Rate Limiting

### Use Cases

* UC8.2.1 — Limitar por IP
* UC8.2.2 — Limitar por store
* UC8.2.3 — Protección contra retry storms

---

## Feature 8.3 — DR / Backup

### Use Cases

* UC8.3.1 — Backup automático
* UC8.3.2 — Restore test
* UC8.3.3 — Runbook DR

👉 ✔ Valor: sistema confiable

---

# 🔐 EPIC 9 — SECURITY

---

## Feature 9.1 — Auth

### Use Cases

* UC9.1.1 — JWT validation strict
* UC9.1.2 — Claims enforcement

---

## Feature 9.2 — Secrets

### Use Cases

* UC9.2.1 — Secret rotation
* UC9.2.2 — Secure storage

---

# 🧪 EPIC 10 — TESTING

---

## Feature 10.1 — Testing pyramid

### Use Cases

* UC10.1.1 — Unit tests (domain)
* UC10.1.2 — Integration tests
* UC10.1.3 — Contract tests
* UC10.1.4 — E2E checkout

👉 ✔ Valor: confiabilidad

---

# 🧭 ORDEN DE EJECUCIÓN (CRÍTICO)

---

## Sprint 1–2

👉 Platform + Core (Epic 1 + 2)

## Sprint 3–4

👉 Commerce + Vertical Slice (Epic 3)

## Sprint 5

👉 Inventory + Experience

## Sprint 6

👉 Edge + LP

## Sprint 7

👉 SRE + Security + Testing

---

# 🔥 PRINCIPIO CLAVE (EL MÁS IMPORTANTE)

Cada Use Case debe cumplir:

> ✔ Deployable
> ✔ Observable
> ✔ No rompe arquitectura
> ✔ Aporta valor real
