# Manual de uso: pipeline gobernado autónomo con Orca y GitHub Issues

Este manual explica cómo usar el pipeline día a día. Las reglas oficiales están en
`CLAUDE.md` (§B.1), `pipeline.md`, `stage-gates.md` y `contracts.md`; si este manual y esos
archivos no coinciden, mandan ellos.

## 1. Quién hace qué

| Pieza | Papel |
|-------|-------|
| **GitHub Issues** | El trabajo pendiente. Cada feature es un issue con el formulario *Pipeline feature*, y ese issue **es** el FeatureSpec. |
| **Orca** | La cabina: un espacio de trabajo por feature (worktree), la terminal donde corre Claude Code, notificaciones en el escritorio y el teléfono, y el PR con sus checks a la vista. |
| **Claude Code** | El orquestador: lanza los agentes, corre los paneles de revisión y aplica los gates. |
| **`ctx.py`** | Las reglas que no dependen del criterio del modelo: estado, gates, alcance por paso, registro de decisiones, entrega y reapertura del PR. |
| **Tú** | Escribes el issue, respondes las preguntas de negocio, revisas y fusionas el PR. |

El pipeline decide todo lo técnico. Solo te pregunta las **decisiones de lógica de
negocio** (definición en CLAUDE.md §B.1), y siempre todas juntas.

## 2. Configuración inicial (una sola vez)

1. **GitHub CLI.** Ejecuta `gh auth status`; debe mostrarte autenticado con tu login.
2. **Logins de confianza.** En `.claude/orchestration/autonomy.json`, la clave
   `github.trustedAuthors` lista los logins cuyos issues pueden iniciar una corrida y cuyos
   comentarios en el PR se aplican. Viene con `RockerInt`; agrega a quien corresponda.
3. **Etiquetas del repo** (si no existen):
   ```bash
   gh label create pipeline --description "Governed pipeline" --color 5319e7
   gh label create maintainer-ack-required --description "L3 or ADR: maintainer ack on merge" --color d93f0b
   ```
4. **Orca:**
   - Agrega el repositorio como proyecto.
   - En **Settings → General → Workspace**, añade como fuente de worktrees externos la carpeta
     *.worktrees* de la raíz del repo. Ahí crea `feature-start` cada feature. Los worktrees de
     los pasos (los que terminan en *--s1*, *--s2*…) duran minutos; no hace falta abrirlos.
   - Activa las notificaciones y, si quieres, la app móvil, para enterarte cuando el pipeline
     te pregunte algo.
   - Si usas el archivo *.worktreeinclude* de Orca (copia archivos ignorados a cada
     worktree nuevo), **no** incluyas `.claude/orchestration/context.json` ni
     `.claude/orchestration/runs/`: cada feature debe empezar con su propio contexto.
5. **Docker** (antes de cualquier corrida que llegue a Gate 5): `docker version` debe
   responder en segundos, y el Kubernetes de Docker Desktop y otros stacks pesados deben
   estar apagados.

## 3. Escribir una feature como issue

Crea el issue con **New issue → Pipeline feature**:

- **FeatureSpec id:** p. ej. `FS-REL-051`. Define el nombre de la rama (`pipeline/fs-rel-051`).
- **Summary:** qué cambia y por qué.
- **Acceptance criteria:** uno por línea. **Es el campo más importante.** Todo lo que dejes
  decidido aquí ya no te lo preguntarán. Escribe el comportamiento que te importa, por ejemplo:
  - *Inbox desactivado: el pipeline corre sin registrar IInboxStore.*
  - *Inbox activado sin IInboxStore: la composición falla al construir, con el código
    dsr.inbox.store_missing.*
  - *El repro de REL-051 pasa en verde a través del contenedor real de DI y pierde el trait
    KnownDefect.*
- **Out of scope:** lo que no se toca.
- **Public surface delta:** `none`, `additive` o `breaking`.
- **Providers / Performance / References:** si aplican.

No uses `|` dentro de los textos.

## 4. Lanzar una corrida

Tienes dos caminos. Elige uno.

**A. Desde la terminal (recomendado).** En la raíz del repo, en `main` actualizado:

```bash
python3 .claude/orchestration/scripts/ctx.py feature-start --issue 123
```

Crea el worktree y la rama, lee el issue, inicializa la corrida y comenta en el issue que
empezó. Luego abre ese worktree en Orca (aparece entre los worktrees externos) y, en su
terminal, ejecuta `claude`.

**B. Desde Orca.** Crea el worktree en Orca vinculado al issue (pega la URL del issue en el
nombre), partiendo de `origin/main`. En su terminal:

```bash
python3 .claude/orchestration/scripts/ctx.py init --issue 123
claude
```

`init` adopta la rama de Orca y toma como base su punto de partida con `main`.

En los dos casos, pega este prompt en Claude Code:

```text
Usa el pipeline gobernado en modo autónomo con el FeatureSpec de esta corrida y llévalo
hasta el PR. Decide todo lo técnico por tu cuenta y pregúntame solo las decisiones de
lógica de negocio, todas juntas.
```

El issue debe estar abierto y haberlo creado un login de `github.trustedAuthors`. Si no,
la corrida no arranca: un issue de un tercero nunca dispara cambios automáticos.

## 5. Mientras corre

La corrida avanza sola por estas etapas:

1. **Macro Plan:** arquitecto + planner, y luego panel de revisores en ciclo hasta que
   aprueben; al final, el control constitucional (`macro-approver`).
2. **Micro Plan:** plan archivo por archivo, con pasos y olas paralelas, y otra vez el panel
   en ciclo.
3. **Implementación:** cada paso en su worktree, en paralelo cuando no dependen entre sí;
   `ctx.py` verifica que cada paso solo toque sus archivos y compila después de cada ola.
4. **Gobernanza:** auditor y panel de código en paralelo, y luego Gate 5 (build, tests,
   IEG y QGS reales).
5. **Entrega:** registros de ejecución, PR con `Closes #<issue>` y comentario en el issue.

Para ver dónde va, en la terminal del worktree:

```bash
python3 .claude/orchestration/scripts/ctx.py status
```

Los planes, reportes de revisores, arbitrajes, decisiones y logs de Gate 5 quedan en
`.claude/orchestration/runs/` del worktree, en la carpeta de la feature.

**No hagas durante la corrida:**

- **No edites archivos ni hagas commits en el worktree.** La verificación de alcance y la de
  árbol limpio detendrían la corrida.
- **No uses el botón Ship de Orca.** El commit, el push y el PR los hace `ctx.py deliver`
  (Gate 6).
- **No anotes diffs en Orca para dar feedback mientras corre.** Escríbele al orquestador en
  la sesión.

## 6. Cuando te pregunta (decisiones de negocio)

Orca te avisa cuando la sesión espera respuesta. Verás todas las preguntas pendientes
juntas, cada una con su identificador (`BD-1`, `BD-2`…), opciones, recomendación e impacto.

- **Responde en la sesión** (en Orca o desde el teléfono). Tus palabras se guardan textuales
  y son obligatorias para todos los agentes durante el resto de la corrida.
- El issue también recibe un comentario con las preguntas, solo como aviso. **Las respuestas
  escritas en el issue no se leen.**
- Si no estás seguro, puedes responder con una condición o pedir más contexto; el
  orquestador no avanza hasta que cada pregunta tenga respuesta.

## 7. Cuando se detiene por otra razón

| Motivo | Qué hacer |
|--------|-----------|
| Violación de una regla cardinal (L4) o escalamiento `constitutional:` | Leer el reporte. Reformular el issue o decidir otra alternativa. |
| Un hallazgo sigue abierto tras la ronda extra del arbitraje | Leer el arbitraje y el reporte del revisor (rutas en el mensaje). Decidir y responder en la sesión. |
| Límite de ciclos de remediación o segundo REJECT del auditor | Revisar el reporte del auditor. Suele indicar un FeatureSpec demasiado grande o mal definido. |
| Tier IEG degradado o violación de alcance repetida | Revisar el paso indicado. Normalmente el Micro Plan debe rehacerse. |
| Gate 5 `BLOCK` | Problema de entorno (Docker, timeouts). Arreglar el entorno y pedir que se reintente Gate 5. |
| Falla `deliver` | Revisar `gh auth status`. La rama ya está empujada; pide repetir `deliver`. |

Para retomar en otra sesión o después de un corte, abre el worktree, ejecuta `claude` y
escribe: "Retoma la corrida del pipeline". El estado sale de `ctx.py status`.

## 8. Revisar el PR

El PR trae:

- un resumen y el nivel de cambio;
- las decisiones de negocio con tus respuestas;
- el resultado del auditor y de los paneles;
- los hallazgos menores y los que el arbitraje dejó pasar;
- el veredicto de Gate 5.

La etiqueta `maintainer-ack-required` indica un cambio L3 o un ADR: revisa con más cuidado
la sección de compatibilidad.

### Si quieres cambios o falla un check

Comenta en el PR (comentario general, revisión o comentario en línea) y luego, en la sesión
del worktree:

```text
Hay feedback en el PR: retoma la corrida con reopen --from-pr y actualiza el PR.
```

El orquestador ejecuta `ctx.py reopen --from-pr`, que junta lo siguiente:

- los checks que fallan ahora (`CI-1`, `CI-2`…);
- tus comentarios desde la última entrega (`PR-1`, `PR-2`…). Solo se toman los de
  `github.trustedAuthors`; los de otros se cuentan y se ignoran.

Después planifica la corrección, la implementa, vuelve a auditar y **actualiza el mismo PR**.
Tus comentarios cuentan como decisión tuya: si piden cambiar comportamiento, se aplican
directamente. Si cambian el alcance, el pipeline rehace el Macro Plan.

### Si `main` avanzó o el PR tiene conflictos

En la sesión, pide: "Sincroniza con main usando reopen --sync-base".

- **Si el merge es limpio**, se vuelve a auditar y a correr Gate 5 sobre el resultado, y se
  actualiza el PR.
- **Si hay conflictos**, el merge se cancela y te toca resolverlos a mano. Después, pide que
  se reintente la gobernanza.

Un PR fusionado o cerrado ya no se puede reabrir: el trabajo nuevo necesita un issue nuevo.

## 9. Merge y limpieza

1. Fusiona el PR en GitHub. El issue se cierra solo por el `Closes #<issue>`.
2. Borra el worktree (desde Orca o con `git worktree remove <ruta>`) y la rama local.
3. Si borras el worktree, se pierden su `context.json` y sus `runs/`, porque no se versionan.
   Si quieres conservarlos, cópialos antes. El resumen ya quedó en el PR y en
   `docs/Claude/MultiAgent-ExecutionLog.md`.

## 10. Varias features en paralelo

- Usa un issue, un worktree y una sesión de Claude Code por feature (en Orca, un espacio de
  trabajo por cada una).
- **El pipeline no coordina entre features.** Si dos features tocan los mismos módulos, la
  segunda en fusionarse tendrá conflictos. Prefiere correr en paralelo features de módulos
  distintos, y usa `reopen --sync-base` en la que quede atrás.
- Cada corrida puede abrir hasta `parallel.maxConcurrentSteps` worktrees de pasos a la vez,
  y cada uno compila. Con Testcontainers y varias features simultáneas, baja ese valor a 2
  o corre menos features a la vez.

## 11. Referencia rápida de `ctx.py`

| Comando | Para qué |
|---------|----------|
| `feature-start --issue N` / `--spec F` | Crear worktree y rama, e iniciar la corrida |
| `init --issue N` / `--spec F` | Iniciar dentro de un worktree que ya existe (p. ej. creado por Orca) |
| `status` / `validate` | Ver dónde va / comprobar el estado |
| `decisions` | Ver el registro de decisiones de negocio |
| `decision-record --id BD-n --answer "…"` | Registrar tu respuesta (lo hace el orquestador) |
| `reopen --from-pr` | Aplicar checks fallidos y tus comentarios del PR |
| `reopen --sync-base` | Traer `main` a la rama de la feature |
| `deliver --body F --dry-run` | Ver qué haría la entrega sin empujar ni abrir el PR |

Los demás comandos (`panel-*`, `step-*`, `gate`, `qgs-gate`, `advance`…) los usa el
orquestador; no hace falta ejecutarlos a mano.

## 12. Problemas frecuentes

| Síntoma | Causa y solución |
|---------|------------------|
| `not in github.trustedAuthors` | El autor del issue no está en la lista. Agrégalo en `autonomy.json` (en `main`) o crea el issue tú. |
| `is not a pipeline FeatureSpec` | El issue no usa el formulario. Créalo con *Pipeline feature* o pon el FeatureSpec en un bloque json. |
| `FeatureSpecDrift` | El issue cambió después de iniciar. Decide si reiniciar (`init --reset`) o devolver el issue a como estaba. |
| `validate` muestra `worktree missing` de un paso | Se borró un worktree de paso. El orquestador debe ejecutar `step-abandon --n X`. |
| Orca no muestra la feature | Falta la fuente de worktrees externos *.worktrees* (§2.4) o hay que refrescar. |
| La sesión perdió el hilo tras una compactación | Pide "Retoma la corrida"; el estado sale de `ctx.py status`, no de la memoria del modelo. |
