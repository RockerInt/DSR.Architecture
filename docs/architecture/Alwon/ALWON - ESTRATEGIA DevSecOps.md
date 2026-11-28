# ALWON - Documento de Estrategia DevSecOps y Arquitectura Cloud (Fase L1 a L3+)

## 1. Resumen Ejecutivo
Para soportar el crecimiento de nuestro monolito .NET inicial (Fase L1) y su futura evolución hacia un sistema altamente distribuido con Kafka y DataLake (Fase L3+), hemos diseñado un ecosistema de desarrollo basado en la filosofía **"Cloud-Native & GitOps"**. 

Este stack consolida la gestión y automatización en **Azure DevOps**, delega la orquestación a **Kubernetes (DOKS)**, minimiza la carga operativa de bases de datos usando **PostgreSQL Gestionado en Digital Ocean**, y logra seguridad y observabilidad de grado empresarial utilizando proyectos maduros de código abierto (Open Source). Al descartar temporalmente licencias de IA como Copilot en L1 y aprovechar nuestros créditos en Digital Ocean, **nuestro costo mensual de licenciamiento (SaaS) será virtualmente de $0 durante la fase inicial**, permitiendo destinar el capital íntegramente al crecimiento del producto.

---

## 2. Desglose del Stack Tecnológico Definitivo

### A. Gestión, Código y CI: Azure DevOps (El "Cerebro")
Consolidamos todas las herramientas de planificación y ejecución en el ecosistema de Microsoft.
*   **Azure Boards:** Sustituye a Jira/Notion para la gestión ágil (Sprints/Kanban), enlazando directamente las historias de usuario con el código fuente.
*   **Azure Repos:** Repositorios Git privados para nuestro código .NET, manifiestos de Kubernetes y módulos de Terraform.
*   **Azure Pipelines (CI):** El motor de Integración Continua. Compilará el código .NET, ejecutará pruebas unitarias y construirá las imágenes de Docker. Para no consumir minutos de nube limitados y agilizar los tiempos, configuraremos **Agentes Autohospedados (Self-hosted runners) en Digital Ocean**.

### B. Automatización de Infraestructura (IaC): Terraform + Atlantis
*   **Terraform:** Herramienta declarativa estándar de la industria que nos permite gestionar toda la infraestructura de Digital Ocean (clústeres, redes, bases de datos) como código versionado, auditable y repetible.
*   **Atlantis:** Intercepta los *Pull Requests* en Azure Repos. Cuando un desarrollador propone un cambio en la infraestructura, Atlantis ejecuta y comenta el resultado del plan en el mismo PR. Una vez aprobado por un líder técnico, lo aplica automáticamente, evitando riesgos de ejecución manual.

### C. Despliegue Continuo (CD) y Entornos: ArgoCD
En lugar de usar scripts frágiles para desplegar, utilizaremos la metodología GitOps con **ArgoCD**.
*   **Estrategia de 3 Entornos (Dev, Stage, Prod):** En L1, utilizaremos un **único clúster de Kubernetes en Digital Ocean**. ArgoCD leerá nuestros repositorios y mantendrá sincronizados tres espacios de nombres separados (`ns-dev`, `ns-stage`, `ns-prod`).
*   Esto asegura que los entornos sean idénticos, aísla las cargas de trabajo de manera eficiente para ahorrar créditos, y prepara la pista para separarlos en clústeres distintos en L3+ sin cambiar la metodología.

### D. Seguridad Integrada (DevSecOps): Snyk + Trivy
Integramos la seguridad desde el primer día ("Shift-Left") como pasos obligatorios en Azure Pipelines:
*   **Snyk:** Escaneará nuestro código .NET y dependencias (SCA) en busca de vulnerabilidades conocidas. También evaluará nuestras configuraciones de Terraform para prevenir puertos expuestos.
*   **Trivy:** Escáner ultra-rápido de código abierto que auditará las imágenes de contenedor Docker dentro del pipeline, bloqueando el despliegue a producción si detecta vulnerabilidades críticas en el sistema operativo base.

### E. Observabilidad de Grado Empresarial: Stack PLG + Tempo
El stack PLG es la alternativa de código abierto a plataformas de alto costo como Datadog. Se alojará en nuestro clúster utilizando el almacenamiento de Digital Ocean.
*   **Prometheus (Métricas):** Recopilará el rendimiento del servidor, pods de K8s, NATS (L1) y eventualmente Kafka (L3+).
*   **Loki (Logs):** Centralizará todos los registros del monolito .NET y K8s usando etiquetas en lugar de indexar texto completo, lo que lo hace altamente eficiente y barato en almacenamiento.
*   **Tempo (Trazas):** Crucial para rastrear el ciclo de vida de un mensaje desde que entra al monolito .NET hasta que llega al DataLake a través de NATS/Kafka.
*   **Grafana:** El panel visual unificado que cruza métricas, logs y trazas de todos los entornos en una sola pantalla.

### F. Base de Datos: PostgreSQL Gestionado en Digital Ocean
En lugar de auto-alojar PostgreSQL dentro del clúster de Kubernetes (lo que requiere una carga operativa masiva para gestionar respaldos, volúmenes persistentes y Disaster Recovery), utilizaremos el servicio DBaaS de Digital Ocean. Esto nos da **parches automáticos, recuperación a un punto en el tiempo (Point-in-Time Recovery) y Alta Disponibilidad (HA)** nativa, permitiendo que el equipo de desarrollo se enfoque en el producto y no en ser DBAs.

---

## 3. Proyección de Costos (L1 hacia L3+)

Nuestra premisa financiera para la Fase L1 es **maximizar el uso de los créditos de Digital Ocean** para todo el cómputo y almacenamiento, mientras mantenemos los costos de licenciamiento (SaaS/Software) lo más cerca posible a $0. *Nota: En L1 no implementaremos GitHub Copilot ($19/mes/usuario) para mantener los gastos bajo control estricto.*

### 3.1 Costos de Licenciamiento SaaS (Gastos "Out of Pocket")
*   **Azure DevOps:** Es gratuito para los primeros 5 usuarios (incluye Boards, Repos, Pipelines). Los usuarios adicionales cuestan $6/mes. Un agente autohospedado es gratuito; si requerimos más agentes en paralelo en el futuro, cuestan $15/mes cada uno. Adicionalmente, el acceso *Stakeholder* (para Founders, PMs) es gratuito e ilimitado.
*   **Snyk:** Utilizaremos la capa gratuita o de desarrollador que es muy generosa para equipos pequeños.
*   **ArgoCD, Atlantis, Trivy, Prometheus, Loki, Tempo, Grafana:** 100% Open Source y gratuitos (solo consumen infraestructura).

| Tamaño del Equipo | Azure DevOps (Licencias) | Agentes CI/CD Extras | Seguridad e IA | **Costo SaaS Mensual (Estimado)** |
| :--- | :--- | :--- | :--- | :--- |
| **3 Personas** | $0 (Incluidos) | $0 (1 Gratis) | $0 (Copilot inactivo) | **$0 / mes** |
| **5 Personas** | $0 (Incluidos) | $0 (1 Gratis) | $0 (Copilot inactivo) | **$0 / mes** |
| **10 Personas** | $30 (5 extra x $6) | $15 (1 Agente extra)| $0 (Copilot inactivo) | **~$45 / mes** |

### 3.2 Proyección de Consumo de Créditos en Digital Ocean (Burn Rate)
Nuestros créditos cubrirán la infraestructura de la aplicación (Monolito .NET) y las herramientas DevOps. Alojar 3 entornos y herramientas de observabilidad en K8s requiere previsión.

*   **Clúster Kubernetes DOKS (3 Entornos + Herramientas DevOps):** Requeriremos nodos robustos para alojar la app en Dev, Stage, Prod y el Stack PLG. Consumo est.: *$120 - $250 / mes*.
*   **PostgreSQL Gestionado (DO):** Clúster de DB para Dev/Stage y un Clúster en Alta Disponibilidad (HA) para Producción. Consumo est.: *$60 - $150 / mes*.
*   **Agentes de Azure DevOps + Atlantis (Droplets):** Servidores de compilación dedicados y automatización IaC. Consumo est.: *$40 - $80 / mes*.
*   **Almacenamiento (Spaces/S3) para Loki, Tempo y Terraform State:** Consumo est.: *$20 - $50 / mes*.

**Burn Rate Estimado Mensual (pagado con créditos DO):** Entre **$240 y $530 / mes**, dependiendo del volumen de datos almacenados en logs/métricas y el tráfico de la aplicación.

---

## 4. Conclusión Estratégica
Este diseño garantiza que en la **Fase L1 no "quemaremos" dinero en efectivo en suscripciones mensuales de software**, sino que capitalizaremos las herramientas gratuitas de grado empresarial de Microsoft (Azure DevOps) y la comunidad Open Source (CNCF). Al mismo tiempo, al usar ArgoCD, Kubernetes y bases de datos gestionadas, la infraestructura nacerá lista para la **Fase L3+** (donde desglosaremos el monolito hacia microservicios, integraremos Kafka y expandiremos nuestros clústeres) sin tener que rediseñar los flujos de trabajo ni re-entrenar al equipo de ingeniería.