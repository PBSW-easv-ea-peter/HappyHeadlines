# Demo-branch: hvad starter hvad

Branch `demo/spm1_5_6_12` (merges ikke til master). Krav: `docs/demo-branch-kravspecifikation.md`. Åbne opgaver: `huskeliste.md`.

Alle scripts kræver kun Docker og bash (Git Bash på Windows). curl, psql, k6 og Flyway kører i containere. Kør dem fra repo-roden.

## Spm 1: asynkron kode og performance

| Klip | Script | Artefakt |
|---|---|---|
| 1–3: stack kører, drafts seedes, k6 mod sync, flag slås om, k6 mod async | `demo/spm1-loadtest.sh [N] [VUs] [delay ms]` (default 300 20 0) | `spm1/results.md` (tilføjes ved hver kørsel) |
| Samme med kunstig skriveforsinkelse (R-08) | `demo/spm1-loadtest.sh 300 20 50` | `spm1/results.md` |
| Flaget slås om midt i en load-test (R-05) | `demo/spm1-switch.sh [sekunder] [req/s]` | output i terminalen |
| 4: ArticleService stoppes, sync fejler, async køer og indhenter (R-10) | `demo/spm1-outage.sh [antal]` | output i terminalen |

På pipelinens images (R-07, R-24): sæt `GHCR_TAG=<fuld sha>` foran, fx `GHCR_TAG=<sha> demo/spm1-loadtest.sh`.

Health for alle services, også til at vise undervejs: `demo/health-status.sh [--watch]`.

## Spm 5: pipeline uden manuelle trin

| Klip | Hvordan | Artefakt |
|---|---|---|
| Commit → CI → build → migrationer → deploy → smoke | push til branchen, se Actions | screenshot af grøn kørsel og job summary |
| Fejlende test stopper alt (R-11) | commit en fejlende test, push, revert | screenshot af rød kørsel |
| Godkender-gate til og fra (R-18) | Settings → Environments → production | to klip |

Vejledning: `spm5-pipeline.md`.

## Spm 6: rollback (skitse + kodegennemgang, ingen video)

| Indhold | Hvor |
|---|---|
| Skitsen (R-19) | `spm6-rollback-flow.md`, billede: `spm6-rollback-flow.png` |
| Pipeline-rollback i koden | `.github/workflows/demo-pipeline.yml` (rollback-trinnet), `deploy/rollback.sh` |
| Swarm-rollback i stack-filen | `docker-compose.yaml`, ankeret `x-deploy` |
| Rollback afprøvet (R-21/R-22) | Actions: kørslen `deploy 2cf880c…` (rød, rullet tilbage til `5ddf1ba`) |
| Manuel rollback (R-23) | Actions → Run workflow med `sha`, eller `gh workflow run demo-pipeline.yml --ref demo/spm1_5_6_12 -f sha=<sha>` |

## Spm 12: Docker og konsistente miljøer

| Klip | Script / fil | Artefakt |
|---|---|---|
| 1: multi-stage Dockerfile | `apps/publish_service/Dockerfile` | |
| 2: forskellen på dev og prod | `docker-compose.dev.yaml` mod `docker-compose.infra.yaml` + `docker-compose.yaml` | `spm12/dev-vs-prod.md` |
| 3: lokal pull af SHA-images og sammenligning af digests (R-24) | `demo/spm12-digests.sh <fuld sha>` | `spm12/digests.md` |

## Deploy lokalt (samme scripts som pipelinen)

```
deploy/deploy.sh all <sha>     # infra → migrationer → apps (kræver Swarm-mode)
deploy/smoke.sh
docker stack rm happyheadlines
```
