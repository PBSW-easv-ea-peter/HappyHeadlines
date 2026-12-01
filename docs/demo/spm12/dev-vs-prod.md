# Spm 12.2: samme images, database og migrationer, forskellig konfiguration

R-03: et diff mellem dev og prod må kun vise konfiguration, orkestrering og migrationernes placering.

| | Dev | Prod |
|---|---|---|
| Fil | `docker-compose.dev.yaml` | `docker-compose.infra.yaml` + `docker-compose.yaml` |
| Start | `docker compose up` | `deploy/deploy.sh` (`docker stack deploy`) |

## Det samme i begge

| | Hvor |
|---|---|
| **Dockerfiles**: multi-stage, `dotnet/sdk:10.0` → `aspnet:10.0-noble-chiseled`, samme `HEALTHCHECK` | `apps/*/Dockerfile` |
| **Images**: med `docker-compose.ghcr.yaml` kører dev de *samme* images (samme digest) som prod | `demo/spm12-digests.sh`, `digests.md` |
| **Databaser og infrastruktur**: `postgres:18-trixie`, `redis:8.8.3-alpine`, `rabbitmq:3-management-alpine` | begge compose-filer |
| **Skema**: samme Flyway-migrationer V1–V6 | `database/migrations/` |
| **Konfigurationsnøgler**: fx `ArticleShards__EU`, `RabbitMQ__HostName`, `ArticleService__BaseUrl` | begge compose-filer |

## Det der er forskelligt, og hvorfor

### 1. Hvor images kommer fra

| Dev | Prod |
|---|---|
| `build:` lokalt → `happyheadlines/<svc>:dev`, eller GHCR-images via `docker-compose.ghcr.yaml` | `ghcr.io/…/happyheadlines/<svc>:${IMAGE_TAG}`, hvor tagget er commit-SHA'en, og deploy fejler uden det |

### 2. Orkestrering: Compose mod Swarm

| | Dev (Compose) | Prod (Swarm) |
|---|---|---|
| Replikaer | 1 af hver | article 3, draft/profanity/comment 2, publish 1 (D1), newsletter 1 |
| Opdatering | container genskabes | rullende, `start-first`, `failure_action: rollback`, `monitor: 30s` |
| Healthcheck | vises i `docker ps`, og `up --wait` venter på den | Swarm handler på den: genstarter unhealthy tasks, ruller en fejlet opdatering tilbage |
| Rækkefølge | `depends_on` med `service_healthy` / `service_completed_successfully` | ingen `depends_on`, fordi Swarm ignorerer det. Rækkefølgen styres af `deploy.sh` |
| Netværk | bridge `happyheadlines-dev` | overlay `happyheadlines-prod`, `attachable` |

### 3. Migrationernes placering (D7)

| Dev | Prod |
|---|---|
| Én Flyway-container pr. database (`articledb-*-migrate`, `draftdb-migrate`), som apps venter på | Et trin i pipelinen (`deploy/migrate.sh`) mellem infra og apps. Swarm ville genstarte en container, der afslutter, og køre migrationen i ring |

### 4. Konfiguration

| | Dev | Prod |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` | `Production` |
| Kilde | `appsettings.Development.json(c)` + enkelte miljøvariabler | **alt** som miljøvariabler i stack-filen |
| Kode der kun kører i Development | Swagger/OpenAPI, `ArticleSeeder` (mock-artikler), CORS `AllowAll` på ArticleService, password-fallback `Postgres1234` | ingen af delene. Mangler et password, fejler servicen ved opstart |
| Publicerede porte | apps **og** databaser, Redis, RabbitMQ (5432–5442, 6379/6380, 5672/15672) | kun apps (8080–8086) og web (8000/8001) |
| RabbitMQ-data | ingen volume | navngiven volume + fast hostname, så køen overlever en ny task |

## "Før" R-03

Den gamle prod-fil kunne ikke starte i Swarm: `git show bf903a9:docker-compose.yaml`

- PublishService manglede RabbitMQ-host og URL'er, og ArticleService manglede shard-forbindelser. Med `Production` kastede de ved opstart.
- CommentService pegede på et Kubernetes-DNS-navn (`appsettings.Production.json`).
- NewsletterService manglede helt.
- Web-klienterne blev bygget fra en mappe, der ikke findes længere.
- `build:` i stedet for registry-images, selvom `stack deploy` ikke kan bygge.
- Flyway-services lå i stacken.
- Der var ingen `update_config`.

Det er et godt eksempel på, at "samme Dockerfile" ikke er nok. Konfigurationen driver også, og den blev først opdaget, da prod skulle køre.

## Til del 3: hvor konsistensen stopper

- **Samme digest ≠ samme opførsel.** Miljø (`Development`/`Production`), konfiguration og orkestrator kan stadig få noget til at virke i dev og fejle i prod. Fx kører `ArticleSeeder` kun i dev, og Swarm genstarter containere, som Compose lader stå.
- **Passwords i klartekst** står i begge filer. Swarm secrets ville løse det i prod, men kræver kodeændringer, fordi secrets monteres som filer under `/run/secrets/`, ikke som miljøvariabler.
- **Compose mod Swarm** er en bevidst forskel (beslutningsloggen). Dev tester ikke rullende opdateringer og rollback, det sker først i pipelinen.
- **CPU-arkitektur:** images bygges til amd64. På en ARM-maskine kører de under emulering: samme digest, men ikke samme ydeevne.
- **Chiseled images** (ingen shell, ingen curl, non-root) gør prod mindre og sikrere, men også sværere at fejlsøge. Derfor prober appen sig selv (`--healthcheck`, D5).

## Gentag selv

```
# Den fulde konfiguration, som hver orkestrator ser den
docker compose -f docker-compose.dev.yaml config
IMAGE_TAG=<sha> docker stack config -c docker-compose.infra.yaml -c docker-compose.yaml

# Samme images i dev som i prod
IMAGE_TAG=<sha> docker compose -f docker-compose.dev.yaml -f docker-compose.ghcr.yaml up -d
demo/spm12-digests.sh <sha>
```
