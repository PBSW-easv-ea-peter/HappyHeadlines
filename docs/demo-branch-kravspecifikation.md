---
course: Development of Large Systems
type: kravspecifikation
week: 48
company: Happy Headlines
branch: demo/spm1_5_6_12
---

# Demo-branch — kravspecifikation

## 1. Formål og afgrænsning

Projektet er afleveret og bestået. Denne branch skal demonstrere funktionalitet og problemstillinger
til den mundtlige eksamen, hvor der trækkes ét spørgsmål, som præsenteres ud fra det. Branchen dækker
praksisdelen af spørgsmål 1.2, 5.2, 6.2 og 12.2. Den merges ikke ind i master.

Pipelinen deployer til et kortlivet miljø på GitHub-runneren. Load-test og demo af spm 1 og 12 køres
på egen maskine. Spm 6 præsenteres som skitse og gennemgang af pipeline-koden, ikke som kørende demo.

| Spm | Praksisdel | Hvad branchen skal kunne vise |
|---|---|---|
| 1.2 | Demonstrer at asynkron kode har en positiv effekt på performance | Målbar forskel mellem sync- og async-publish (p50/p95, throughput) |
| 5.2 | Vis en pipeline, der eliminerer manuelle steps fra deployment-workflowet | CI → build → migrationer → deploy → smoke test uden manuelle steps |
| 6.2 | Skitser en fremgangsmåde til rollback-mekanismer i en CI/CD-pipeline | Skitse af rollback-flowet og gennemgang af koden: versionerede images, Swarm-rollback (pr. service) og rollback-trinnet i pipelinen (pr. release) |
| 12.2 | Demonstrer hvordan Docker skaber et konsistent udviklings- og produktionsmiljø | Samme images, database og migrationer i dev og prod — forskellig konfiguration |

## 2. Præsentation og demo

Hvert spørgsmål præsenteres i tre dele:

1. **Teori** — PowerPoint.
2. **Praksis** — bryder ud af PowerPoint: video, kodegennemgang eller terminal.
3. **Kritisk tænkning** — tilbage i PowerPoint, med fordele og ulemper over for hinanden.

Underviseren vil have en live præsentation, men anbefaler video til praksisdelen, fordi live-demoer
kan fejle af tekniske årsager. Der må ikke tales i videoen. Al forklaring sker live, mens videoen
kører eller er sat på pause.

Det giver følgende krav til alle demoer:

- **Synligt på skærmen.** Det, der sker, skal kunne ses uden lyd: variant, SHA, status og resultat
  skal fremgå af log, terminal eller UI.
- **Korte klip.** Flere korte klip pr. spørgsmål frem for én lang video, så der kan pauses og
  forklares. Ventetid (builds, opvarmning) klippes ud eller vises hurtigere.
- **Billig genoptagelse.** Hver demo kan startes med ét script (R-25).
- **Resultater uden for videoen.** Tal og sammenligninger findes også som statiske artefakter til
  slides, så der kan vendes tilbage til dem i del 3 og under eksaminationen (R-26).

### Foreløbig klipliste pr. spørgsmål

| Spm | Form i del 2 | Klip / indhold | Artefakter til slides | Krav der føder del 3 |
|---|---|---|---|---|
| 1 | Stumme klip | 1) Stack kører, drafts seedet. 2) k6 mod sync. 3) Flaget slås om, k6 mod async. 4) ArticleService stoppes: sync fejler, async køer og indhenter (R-10). | k6-tabel (p50/p95/throughput), end-to-end-tid (R-27), evt. Grafana-screenshot | R-08, R-10, R-27 |
| 5 | Stumme klip | 1) Commit → CI. 2) Fejlende test stopper alt (R-11). 3) Build/push med SHA. 4) Migrationer → deploy → smoke test grøn. 5) Godkender-gate til og fra (R-18). | Screenshot af rød og grøn pipeline, workflow-graf, digest-log | R-16, R-18, kortlivet runner |
| 6 | Skitse + live kodegennemgang (ingen video) | Skitsen (R-19) → workflow-YAML: deploy, smoke test, rollback-trin (R-21) → stack-filens `update_config` | Skitsen | R-05 (disable) over for R-21 (rollback), V3/V5-migrationerne |
| 12 | Stumme klip, evt. live | 1) Multi-stage Dockerfile. 2) Diff mellem dev- og prod-compose. 3) Lokal pull af SHA-image og digest-sammenligning (R-24). | Diff dev/prod, digests side om side | Passwords i compose, Swarm mod Compose, chiseled images, prod-compose før R-03 |

## 3. Krav

Prioritet: **Must** = påkrævet for at spørgsmålet kan demonstreres. **Should** = styrker demoen
væsentligt. **Could** = tilvalg, hvis der er tid.

### Fundament

| ID | Krav | Spm | Prio | Acceptkriterium |
|---|---|---|---|---|
| R-01 | Alle backend-services har `/health/live` (processen kører) og `/health/ready` (afhængigheder som DB og RabbitMQ svarer). | 5, 6 | Must | `curl` giver 200. Stoppes en afhængighed, giver `/health/ready` 503. |
| R-02 | Alle .NET-services har en container-`HEALTHCHECK`, der kalder appen selv med `--healthcheck` (D5). Argumentet håndteres før hosten bygges. Helperen ligger i `apps/shared`. | 5, 6 | Must | `docker inspect` viser status `healthy`. En service med fejlende `/health/ready` bliver `unhealthy`. |
| R-03 | Prod-stacken (`docker-compose.yaml`) forbliver en Swarm-stack: images fra `ghcr.io/...:${IMAGE_TAG}`, samme services og nødvendige konfiguration som dev, replikaer pr. service og `update_config` med `failure_action: rollback`. Flyway-migrate-services indgår ikke i stacken, fordi Swarm genstarter containere, der afslutter. Migrationer køres i pipelinen (R-13, D7). `publishservice` har `replicas: 1` (D1). | 5, 6, 12 | Must | `IMAGE_TAG=<sha> docker stack deploy` starter hele systemet uden migrate-services. Et diff mellem dev og prod viser kun konfiguration, orkestrering og migrationernes placering. |

### Spm 1 — Asynkron design

| ID | Krav | Spm | Prio | Acceptkriterium |
|---|---|---|---|---|
| R-04 | PublishService har to publish-varianter. **Sync** sender `PublishedArticleEvent` til et nyt endpoint i ArticleService og venter på svaret. Endpointet kalder `CreatePublishedAsync`, ligesom køforbrugeren, så begge varianter laver præcis samme skrivning (D9). **Async** lægger `PublishedArticleEvent` på køen som i dag. | 1 | Must | Samme draft kan publiceres i begge varianter. Varianten fremgår af log og trace. Et gentaget sync-kald med samme `DraftId` opretter ikke en ny artikel. |
| R-05 | Varianten kan skiftes under drift via et admin-endpoint i PublishService (D1). | 1, 6 | Must | Flaget slås om midt i en load-test uden genstart, og skiftet kan ses i målingerne. |
| R-06 | SQL-script, der opretter N godkendte drafts før en load-test (D2). Scriptet er ikke en Flyway-migration og køres før hver kørsel, fordi publicerede drafts ikke kan publiceres igen. Sync og async får hver sin batch. | 1 | Must | En load-test med N requests giver 0 svar med `409 Conflict`. |
| R-07 | k6-script i repoet kører N samtidige publish-requests mod lokal stack med SHA-images fra GHCR. Måler p50, p95 og throughput pr. variant. Throughput er publish-requests pr. sekund, ikke gemte artikler pr. sekund (se R-27). | 1, 12 | Must | To kørsler giver en sammenlignelig tabel med sync og async. |
| R-08 | ArticleServices skrivning har en konfigurerbar kunstig forsinkelse. Default 0. Bruges den, oplyses det åbent til eksamen. | 1 | Should | Målingen er kørt både med og uden forsinkelse, og værdien er dokumenteret. |
| R-09 | k6-resultater vises i Grafana (k6 → Prometheus remote write). | 1 | Could | Dashboard viser p50/p95 pr. variant. |
| R-10 | Demo hvor ArticleService stoppes: sync fejler, async lægger beskederne i kø og indhenter bagefter. Leverer materiale til del 3 (availability over for kompleksitet). | 1 | Should | Ses i et klip: sync-kald fejler, beskeder står i køen (RabbitMQ management), og køen tømmes, når ArticleService startes igen. |
| R-27 | End-to-end-tid for async: tiden fra publish-kaldet til artiklen er gemt måles for samme load-test, fx ud fra traces eller `PublishDate` mod tidspunktet for skrivningen. | 1 | Should | Tabellen fra R-07 har en kolonne med end-to-end-tid for begge varianter. |

### Spm 5 — Automation og DevOps

| ID | Krav | Spm | Prio | Acceptkriterium |
|---|---|---|---|---|
| R-11 | CI kører ved push til demo-branchen. CD starter kun, når CI er grøn. Retter de to kendte fejl: CD på lukkede PR'er uden merge, og CD uafhængigt af CI. | 5 | Must | En commit med en fejlende test giver hverken image eller deploy. |
| R-12 | Hver kørsel bygger alle services med commit-SHA som tag (D3). | 5, 6, 12 | Must | Alle images findes i GHCR for hver SHA. |
| R-13 | Migrationer (Flyway) kører som eget trin i pipelinen før `stack deploy`. Fejler de, stopper pipelinen. | 5, 6 | Must | En fejlende migration giver en rød pipeline og intet deploy. |
| R-14 | Deploy-job på runneren: `docker swarm init` → migrationer → `docker stack deploy --with-registry-auth` med `IMAGE_TAG=<sha>` → log af image-digests (manifest-digest som i `RepoDigests`). | 5, 6, 12 | Must | Jobloggen viser, at stacken kører, og hvilke digests der kørte. |
| R-15 | Smoke test mod `/health/ready` efter deploy. Fejler den, fejler pipelinen. | 5, 6 | Must | En brudt service giver en rød pipeline. |
| R-16 | Security-job med Gitleaks og `dotnet list package --vulnerable`. | 5 | Should | Jobbet ses i pipelinen før build. |
| R-17 | Trivy-scan af images før push. | 5 | Could | Rapporten ses i jobloggen. |
| R-18 | GitHub Environment "production" med en godkender, der kan slås til og fra. Leverer materiale til del 3 (regulerede brancher over for SaaS). | 5 | Should | Et klip viser pipelinen køre med og uden manuel gate (Continuous Delivery vs. Deployment). |

### Spm 6 — Recovery

| ID | Krav | Spm | Prio | Acceptkriterium |
|---|---|---|---|---|
| R-19 | Skitse af rollback-flowet i `docs/` med jobs, fejl-gren og migrationstrinnet markeret. | 6 | Must | Skitsen dækker alle trin fra commit til rollback, inkl. hvor databasen kan forhindre rollback. |
| R-20 | ~~Lokal Swarm-demo af automatisk og manuel rollback.~~ Udgår (D6). Swarm-rollback (`failure_action: rollback`) vises i stack-filen under kodegennemgangen. | 6 | Udgår | — |
| R-21 | Fejler smoke testen på runneren, deployer pipelinen SHA'en fra sidste succesfulde deploy-kørsel og kører smoke testen igen (D4). Trinnet er det konkrete, der gennemgås i koden. | 6 | Should | Rollback-trinnet findes i workflowet og er kørt mindst én gang med R-22, hvor forrige gode version endte med at køre. |
| R-22 | En commit, der bevidst bryder et health-endpoint, til afprøvning af R-21. | 6 | Should | Kan reproduceres. |
| R-23 | Manuel rollback via `workflow_dispatch` med en valgt SHA. | 6 | Could | Den valgte SHA bliver deployet. |

### Spm 12 — Virtualisering

| ID | Krav | Spm | Prio | Acceptkriterium |
|---|---|---|---|---|
| R-24 | Dev kan køre på de samme SHA-images fra GHCR via en override-fil i stedet for at bygge lokalt. | 12 | Must | Digest efter lokal pull (`RepoDigests` i `docker image inspect`, ikke `Id`) er lig med den digest, deploy-jobbet loggede. |

### Tværgående — demo og præsentation

| ID | Krav | Spm | Prio | Acceptkriterium |
|---|---|---|---|---|
| R-25 | Hver demo i kliplisten (afsnit 2) kan startes med ét script, fx seed drafts → start stack → kør k6. | 1, 5, 12 | Should | En demo kan optages igen uden manuelle forberedelsestrin ud over at køre scriptet. |
| R-26 | Statiske artefakter til slides pr. spørgsmål, som angivet i kliplisten (afsnit 2). | 1, 5, 6, 12 | Must | Artefakterne ligger i `docs/` eller præsentationsmappen og svarer til den seneste optagelse. |

Allerede opfyldt og kræver ikke nyt arbejde: multi-stage Dockerfiles (SDK → chiseled runtime) og
fælles Flyway-migrationer for dev og prod.

## 4. Beslutningslog

| ID | Beslutning | Valg | Begrundelse |
|---|---|---|---|
| D1 | Hvor bor sync/async-flaget? | Admin-endpoint i PublishService (in-memory) | Mindst arbejde. Er et ops-toggle (Hodgson) og genbruges i spm 6.1. Kræver at PublishService kører som én instans, derfor `replicas: 1` i prod-stacken. Med flere replikaer ville flaget kun ramme én af dem. |
| D2 | Testdata til load-test | SQL-script med N godkendte drafts | Det rigtige publish-flow måles. Et test-endpoint uden draft/profanity ville ikke måle det rigtige flow. |
| D3 | Images pr. SHA | Byg alle services hver gang | Ét tag svarer til ét komplet system, hvilket gør deploy og rollback simple. |
| D4 | Forrige version ved pipeline-rollback | SHA fra sidste succesfulde deploy-kørsel (`gh run list ... --status success`) | "Last known good" frem for "commit'en før". Første kørsel har intet at rulle tilbage til, hvilket er en pointe om rollback window. |
| D5 | Healthcheck i chiseled images | Appen prober sig selv (`--healthcheck`) | Bevarer chiseled. Prisen er en ny .NET-proces pr. interval, så intervallet holdes på 10–15 s. |
| — | Orkestrering | Swarm i prod, Compose i dev | Replikaer pr. service, rolling updates og indbygget rollback. Forskellen i orkestrator nævnes åbent i spm 12. |
| — | Deploy-mål | GitHub-runneren (kortlivet, én node) | Ingen server eller SSH-opsætning. Mekanismen er ægte, målet er ikke. |
| — | Load-test og lokale demoer | Egen maskine | Stabile målinger. |
| D6 | Form for spm 6.2 | Skitse og live kodegennemgang, ingen video. R-20 udgår, R-21 bliver Should. | Spørgsmålet beder om en skitse. Gennemgangen bliver konkret, når rollback-trinnet findes i koden. |
| D7 | Hvor kører migrationer i prod? | Kun som trin i pipelinen, ikke som services i stacken | Swarm ignorerer `depends_on` og genstarter containere, der afslutter. |
| D8 | Video i praksisdelen | Stumme klip, forklaret live | Underviserens krav: live præsentation, video som sikring, ingen tale i videoen. |
| D9 | Hvordan skriver sync-varianten? | Nyt endpoint i ArticleService, der tager `PublishedArticleEvent` og kalder `CreatePublishedAsync` | Sync og async laver samme arbejde, så målingen viser kun forskellen på transport. Ingen oversættelse af sektion i PublishService, og idempotens på `DraftId` gælder for begge. |

## 5. Ikke-krav

- Ingen Kubernetes og ingen rigtig produktionsserver.
- Ingen secrets-håndtering ud over GitHub secrets. Passwords i compose-filerne er et kendt problem og bruges som kritikpunkt i spm 12.
- Branchen merges ikke til master.

## 6. Åbne punkter og forbehold

- **Forskellen mellem sync og async kan blive lille.** Publish-svaret domineres af kald til DraftService og ProfanityService, som er ens i begge varianter. Mål først uden R-08 og vurder ud fra tallene.
- **Køen gør ikke det samlede arbejde hurtigere.** R-07 måler svartid og throughput for publish-kald. R-27 viser end-to-end-tiden, så det kan siges præcist i del 3, hvad async forbedrer, og hvad det ikke forbedrer.
- **Ikke-bagudkompatible migrationer.** `V3__drop_journalist_ownership` og `V5__article_id_to_uuid` er eksempler på ændringer, der forhindrer rollback af et image. Bruges i spm 6.
- **Swarm-rollback på runneren.** Runneren starter tom, så Swarm har ingen tidligere spec at rulle tilbage til. Rollback på runneren er derfor en ny deploy af forrige SHA (R-21), ikke `docker service rollback`. Pointe til spm 6: forrige SHA kører mod et skema, som den nye versions migrationer allerede har ændret.
- **Prod-compose er ude af sync med dev.** Prod mangler konfiguration (fx RabbitMQ-host til PublishService), mangler NewsletterService og bruger de gamle web-klienter. Det rettes i R-03 og kan bruges som "før"-eksempel i spm 12.
- **Kendt begrænsning ved healthchecks.** En healthcheck fanger kun det, den tjekker. En version, der er healthy men funktionelt forkert, kræver disable (R-05) eller manuel rollback (R-23). Pointe til spm 6 del 3.
- **Plan B: deploy til pre-production på s500 via Tailscale.** Bruges, hvis deploy på runneren ikke
  duer, fx fordi Actions-kvoten eller GHCR-lageret ikke rækker på et privat repo, eller fordi R-18
  ikke kan slås til (deployment protection rules kræver offentligt repo på GitHub Free). s500 er et
  pre-production-miljø, ikke production, så ikke-kravet om ingen produktionsserver gælder stadig.
  BreakingTheBeat-pipelinen er inspiration. Ved skift ændres:
  - **Deploy-mål** (beslutningsloggen): s500 som vedvarende pre-production i stedet for runneren.
  - **R-14:** Deploy-jobbet forbinder via Tailscale (auth key som GitHub secret) og kører
    `docker stack deploy` over SSH (nøgle som GitHub secret). Host key verificeres via `known_hosts`,
    ikke `StrictHostKeyChecking=no` som i BreakingTheBeat. Ingen `docker swarm init` pr. kørsel.
  - **R-21:** Swarm har historik, så rollback kan bruge den tidligere service-spec og ikke kun en ny
    deploy af forrige SHA. R-20 kan genovervejes.
  - **R-13 og spm 6:** Databasen lever videre, så migrationer rammer et skema med data. Pointen om
    ikke-bagudkompatible migrationer kan vises, ikke kun forklares.
  - **R-18:** Environment navngives efter pre-production, ikke "production".
  - **Ulempe:** Spm 5, 6 og 12 afhænger af, at én server er oppe. Bruges som pointe til spm 10.
