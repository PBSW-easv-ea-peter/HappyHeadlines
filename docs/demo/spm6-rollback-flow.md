# Spm 6.2: skitse af rollback i CI/CD-pipelinen (R-19)

Skitsen viser flowet fra commit til rollback, sådan som det er implementeret i `.github/workflows/demo-pipeline.yml` og `deploy/`. Den præsenteres live sammen med koden (D6).

> Mermaid vises på GitHub, men ikke i PowerPoint. Til slides: brug `spm6-rollback-flow.png` (renderet fra diagrammet nedenfor). Ændres diagrammet, kan det eksporteres igen via https://mermaid.live.

## Flow

```mermaid
flowchart TD
    commit([Commit pushet til demo/spm1_5_6_12])
    commit --> ci[CI: build + test]
    commit --> sec[Security: Gitleaks + sårbare pakker]

    ci -- rød --> stopCI([Stop: intet image, intet deploy])
    sec -- rød --> stopCI
    ci -- grøn --> build
    sec -- grøn --> build

    build["Build × 8<br/>tag = commit-SHA<br/>Trivy-rapport → push til GHCR"]
    build --> gate{Godkender på<br/>environment production?}
    gate -- afvist --> stopGate([Stop: ingen release])
    gate -- godkendt / ingen gate --> infra

    infra[Deploy infrastruktur<br/>databaser, Redis, RabbitMQ]
    infra --> migrate[/"Migrationer (Flyway)<br/>V1 … V6"/]
    migrate -- fejler --> stopMig([Stop: rød pipeline<br/>INGEN rollback])
    migrate -- ok --> apps

    apps["Deploy apps :SHA<br/>rullende opdatering pr. service<br/>start-first, failure_action: rollback"]
    apps -- "task aldrig healthy<br/>(kun ved update)" --> swarmRb[["Swarm-rollback pr. service<br/>→ rollback_completed"]]
    swarmRb --> failed
    apps -- "konvergerer ikke<br/>(ny stack: ingen tidligere spec)" --> failed
    apps -- konvergeret --> smoke[Smoke test<br/>/health/ready = 200 på alle services]
    smoke -- grøn --> done([Release kører<br/>= ny 'last known good'])
    smoke -- rød --> failed

    failed{{Release fejlet}} --> lkg{Findes en tidligere<br/>grøn deploy-kørsel?}
    lkg -- nej --> noWindow([Intet rollback-vindue<br/>rød pipeline])
    lkg -- ja --> rb["Pipeline-rollback pr. release<br/>images :forrige-SHA<br/>+ forrige commits stack-filer"]
    rb --> rbSmoke[Smoke test igen]
    rbSmoke --> red([Forrige release kører<br/>pipelinen er alligevel rød])

    db[("Databasen<br/>ruller IKKE tilbage")]
    migrate -.-> db
    rb -. "forrige version kører mod<br/>det NYE skema" .-> db

    classDef stop fill:#fde2e2,stroke:#c0392b,color:#000
    classDef ok fill:#e2f5e2,stroke:#27ae60,color:#000
    classDef warn fill:#fff4d6,stroke:#d68910,color:#000
    class stopCI,stopGate,stopMig,noWindow,red stop
    class done ok
    class migrate,db,failed warn
```

## De to rollback-niveauer

| | Swarm-rollback | Pipeline-rollback |
|---|---|---|
| Hvad | Én service tilbage til forrige spec | Hele releasen tilbage til sidste gode SHA |
| Udløses af | Nye tasks bliver ikke healthy under en rullende opdatering | Apps konvergerer ikke, eller smoke test fejler |
| Hvor | `update_config.failure_action: rollback` i `docker-compose.yaml` | Trinnet *Rollback to last known good* + `deploy/rollback.sh` |
| Kræver | En tidligere spec, altså at stacken allerede kørte | En tidligere grøn deploy-kørsel (D4) |
| Set i demoen | Lokalt: `rollback_completed` efter ca. 60 s | På runneren: `2cf880c → 5ddf1ba` (R-22) |

På runneren starter stacken tom hver gang, så Swarm har intet at rulle tilbage til. Der er det pipelinens rollback, der virker.

## Hvor databasen kan forhindre rollback

Migrationer kører **før** apps og rulles **aldrig** tilbage (`deploy/rollback.sh` kører ikke `migrate.sh`). Efter en rollback kører den forrige version altså mod det skema, den fejlede release har migreret til.

| Migration | Type | Kan forrige image køre mod det nye skema? |
|---|---|---|
| `V6__add_stored_at` | Expand: ny kolonne med default | **Ja.** Den gamle kode kender ikke kolonnen, og databasen udfylder den selv. |
| `V3__drop_journalist_ownership` | Contract: dropper `articles.journalist_id` og tabellen `journalists` | **Nej.** Den gamle kode skriver `journalist_id` og joiner `journalists`. Begge findes ikke længere. |
| `V5__article_id_to_uuid` | Erstatter primærnøglen `BIGINT` med `UUID` (også i `photos`) | **Nej.** Den gamle kode forventer `BIGINT`-id'er. |

Pointen er, at rollback-vinduet ikke bestemmes af, hvor mange images der ligger i registret. Det bestemmes af, om den nyeste migration er bagudkompatibel. Derfor expand/contract: udvid skemaet i én release, og fjern først det gamle, når ingen version, man kunne rulle tilbage til, bruger det (`database/migrations/README.md`).

## Kodegennemgang i rækkefølge

1. `.github/workflows/demo-pipeline.yml`: jobkæden `needs: [ci, security]` → `build` → `deploy`. Trinnene `infra`, `migrate`, `apps` og `smoke` har hver sit `id`.
2. Rollback-trinnets `if: failure() && (steps.apps.outcome == 'failure' || steps.smoke.outcome == 'failure')`: en fejlet migration udløser *ikke* rollback.
3. `deploy/rollback.sh`:
   - `gh run list … --status success` finder sidste gode SHA.
   - `git worktree add` henter den commits stack-filer.
   - Migrationer springes over.
4. `deploy/deploy.sh`, `wait_converged`: rapporterer Swarms egen `rollback_completed` som en fejlet release.
5. `docker-compose.yaml`, ankeret `x-deploy`: `update_config` (start-first, failure_action: rollback, monitor: 30s) og `rollback_config`.

## Til del 3: rollback mod disable

- **Rollback (R-21/R-23)** fjerner hele releasen. Det er langsomt (minutter), rammer alt, og databasen følger ikke med.
- **Disable via feature-flag (R-05)** slår én adfærd fra på sekunder uden deploy. Det kræver, at flaget er bygget ind på forhånd, og det giver kompleksitet i koden.
- **Healthchecks fanger kun det, de tjekker.** En release, der er healthy men funktionelt forkert, opdages kun af monitorering, og så er det et menneske, der vælger disable eller manuel rollback.
