# Huskeliste: demo-branch

Skrevet 2026-12-01, efter fase 0–5 er færdige og pushet. Pipelinen er verificeret på GitHub (grøn deploy `5ddf1ba`, R-22-rollback, revert, manuel deploy R-23).

## A. Det kun du kan gøre (GitHub og optagelser)

1. **Tjek GHCR-pakkernes synlighed.** Du finder dem på GitHub-organisationen under *Packages*. Der er 8 pakker under `happyheadlines/…`.
   - Hvis de er **private**, skal du enten gøre dem public eller køre `docker login ghcr.io` med et PAT med `read:packages`.
   - Uden adgang virker hverken `GHCR_TAG=…` eller digest-sammenligningen (`demo/spm12-digests.sh`).
2. **R-18, godkender-gaten:** *Settings → Environments → production → Required reviewers*. Optag ét klip, hvor pipelinen venter på *Review deployments*, og ét uden gaten. Vejledningen står i `docs/demo/spm5-pipeline.md`.
3. **Screenshots til spm 5:**
   - workflow-grafen fra en grøn kørsel,
   - den røde security-kørsel (Gitleaks) eller den røde R-22-kørsel,
   - job summary med digests.
4. **De rigtige spm 1-optagelser** på pipelinens images, med en grøn SHA, fx `5ddf1ba3f6c2593d56e08176c2376a5f4ae10bdf`:
   ```
   GHCR_TAG=<sha> demo/spm1-loadtest.sh 300 20 0
   GHCR_TAG=<sha> demo/spm1-loadtest.sh 300 20 50
   demo/spm1-switch.sh
   demo/spm1-outage.sh
   ```
   Den første kørsel opretter `docs/demo/spm1/results.md`. Den skal committes, fordi den er artefaktet til slides.
5. **Læs koden igennem**, så du kan forklare den til eksamen. Start med:
   - `apps/publish_service/src/PublishService/Features/Publish/PublishDraftHandler.cs` (sync og async),
   - `apps/article_service/src/ArticleService/Publishing/PublishedArticleWriter.cs`,
   - `deploy/deploy.sh` (`wait_converged`),
   - `deploy/rollback.sh`.

## B. Til diskussion med gruppen (del 3)

- **Async-consumeren** tager én besked ad gangen, og derfor er e2e-tiden 1,4 s ved 50 ms forsinkelse. Skal det forblive et diskussionspunkt ("kø-baseret design flytter flaskehalsen, det fjerner den ikke"), eller skal det rettes (`ConsumerDispatchConcurrency`)?
- **Admin-endpointet** til publish-mode har ingen autentificering, og passwords står i klartekst i compose-filerne (spm 12).
- **Healthchecks fanger kun det, de tjekker.** En fejl, der først viser sig efter 5 timer, kræver monitorering og alarmer og derefter disable (R-05) eller manuel rollback (R-23).

## C. Ikke verificeret

- Trace-tagget `publish.variant` i Tempo, fordi monitoring-stacken ikke kørte.
- `GHCR_TAG`-overriden i dev. Den er kun valideret med `docker compose config`.

## D. Fase 6: hvad der laves, og hvad du skal være obs på

Fase 6 handler mest om dokumentation. Der er ét nyt script, og resten er artefakter til slides og eksamination.

### 1. `demo/spm12-digests.sh <sha>` (R-24, spm 12)

**Formål:** bevise at dev kører *præcis* de samme images som prod.

**Hvad scriptet gør:**
1. Puller de 8 images via `docker-compose.ghcr.yaml`.
2. Læser `RepoDigests` lokalt.
3. Henter digests fra deploy-jobbets log med `gh run view --log`.
4. Stiller dem side om side med ✓ eller ✗.

**Vær obs på:**
- **`RepoDigests`, ikke `Id`.** `Id` er en lokal hash af image-konfigurationen og er ikke det samme som registry-digesten. Den forveksling er en klassisk eksamensfælde.
- **Kræver GHCR-adgang** (punkt A1) og at `gh` er logget ind.
- **CPU-arkitektur:** images er bygget til amd64 på runneren. Har nogen i gruppen en ARM-Mac, kører de images under emulering. Digesten er den samme, men det er langsomt, og det er en pointe om grænserne for "samme miljø".

### 2. `docs/demo/spm6-rollback-flow.md` (R-19, spm 6)

**Formål:** skitsen, som spm 6.2 beder om. Den bliver et Mermaid-diagram fra commit til rollback.

**Det skal tydeligt vise:**
- Fejlgrenene: security, migration (pipelinen stopper uden rollback) og apps/smoke (rollback).
- **Databasen som "point of no return":** migrationer ruller ikke tilbage. V6 er ufarlig, V3 og V5 ville blokere.
- De to rollback-niveauer:
  - **Swarm** pr. service: automatisk, men kræver en tidligere spec.
  - **Pipeline** pr. release: images og stack-filer fra sidste gode SHA.

**Vær obs på:**
- Mermaid vises på GitHub, men **ikke i PowerPoint**. Til slides skal diagrammet eksporteres som billede, fx via mermaid.live.
- Skitsen skal matche koden præcis, for underviseren kan bede dig vise hvert trin i YAML'en (D6).

### 3. `docs/demo/spm12/` (spm 12)

**Formål:** sammenligning af dev og prod samt digests side om side.

**Vær obs på:**
- **Et rå `diff` er ulæseligt,** fordi prod er delt i to filer, og strukturen er en anden. Derfor bruges en kurateret sammenligning pr. service, der viser det, R-03 siger: kun konfiguration, orkestrering og migrationernes placering.
- **"Før"-eksemplet:** den gamle, ødelagte prod-compose kan hentes med `git show bf903a9:docker-compose.yaml`. Den er god til del 3.
- Diff'en viser passwords i klartekst. Det er bevidst som kritikpunkt, men husk det, hvis materialet deles uden for gruppen.

### 4. `docs/demo/README.md` (R-25, R-26)

Et indeks: pr. spørgsmål, hvilket script der starter hvilket klip, og hvor artefakterne ligger.

### Rækkefølgen betyder noget

R-26 kræver, at artefakterne *svarer til den seneste optagelse*. Lav derfor optagelserne (punkt A4) **før** eller **sammen med** fase 6, ellers passer tal og digests ikke sammen. Scripts, der genererer artefakterne, gør det let at opdatere dem efter en ny optagelse.

**Spørgsmål at tænke over:** I spm 12 påstår I, at Docker giver et *konsistent* miljø. Digest-sammenligningen viser, at koden er identisk. Hvilke forskelle mellem dev og prod kan stadig få noget til at virke i dev og fejle i prod, selvom digesten er ens?
