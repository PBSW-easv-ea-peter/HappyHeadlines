# Spm 5 og 6: pipeline, deploy og rollback

Workflow: `.github/workflows/demo-pipeline.yml`. Kører ved push til `demo/spm1_5_6_12` og manuelt via *Actions → Demo pipeline → Run workflow*.

```
push ─┬─ CI (build + test) ──────┐
      └─ Security (Gitleaks,     ├─ Build × 8 (tag = commit-SHA, Trivy-rapport, push til GHCR)
         sårbare pakker) ────────┘      └─ Deploy (environment: production)
                                             swarm init → infra → migrationer → apps → smoke test
                                             └─ fejler apps/smoke: rollback til sidste gode SHA → smoke → rød alligevel
```

| Trin | Script | Krav |
|---|---|---|
| Infra (databaser, Redis, RabbitMQ) | `deploy/deploy.sh infra` | R-03 |
| Migrationer, stopper ved første fejl | `deploy/migrate.sh` | R-13 |
| Apps på `ghcr.io/...:<sha>`, logger digests | `deploy/deploy.sh apps <sha>` | R-14 |
| `/health/ready` på alle services | `deploy/smoke.sh` | R-15 |
| Rollback til sidste gode deploy | `deploy/rollback.sh <sha>` | R-21, D4 |

## Klip til spm 5

1. **Commit → CI**: push en lille ændring og vis workflow-grafen i Actions.
2. **Fejlende test stopper alt (R-11)**: commit en test, der fejler (fx `Assert.True(false)`), push, og vis at *Build* og *Deploy* aldrig starter. Revert bagefter.
3. **Build/push med SHA (R-12)**: åbn et build-job og vis image-navnet `...:<sha>` og Trivy-rapporten.
4. **Migrationer → deploy → smoke test grøn**: åbn deploy-jobbet. Job summary viser de kørende images med digest.
5. **Godkender-gate (R-18)**: se nedenfor.

## Godkender-gate til og fra (R-18)

Environment `production` oprettes automatisk ved første kørsel.

- **Til** (Continuous Delivery): *Settings → Environments → production → Required reviewers* → tilføj dig selv → *Save protection rules*. Deploy-jobbet venter nu på *Review deployments*.
- **Fra** (Continuous Deployment): fjern reviewer igen.

## Rollback (spm 6, R-21/R-22/R-23)

**Pipeline-rollback (R-22)**: sæt `Health__ForceUnready: "true"` på `articleservice` i `docker-compose.yaml`, commit og push. Forventet:

1. Smoke test fejler (articleservice svarer 503).
2. *Rollback to last known good* finder SHA'en fra sidste grønne kørsel og deployer den med *dens egne* stack-filer.
3. Smoke test grøn igen, men kørslen er rød. Releasen fejlede.

Ryd op med `git revert <commit>` og push.

**Manuel rollback (R-23)**: *Run workflow* med `sha` = en tidligere grøn SHA, eller:

```
gh workflow run demo-pipeline.yml --ref demo/spm1_5_6_12 -f sha=<fuld sha>
```

Kun deploy-jobbet kører.

## Pointer til del 3

- **Swarm-rollback kontra pipeline-rollback.** Lokalt, hvor stacken allerede kører, ruller Swarm selv en service tilbage, når de nye tasks aldrig bliver healthy (`failure_action: rollback`, ses som `rollback_completed`). På runneren er stacken ny hver gang og har ingen tidligere spec, så der er det pipelinens rollback-trin, der redder releasen.
- **En release er image + konfiguration.** Rollback bruger den forrige commits stack-filer, ikke de nye. Ellers ville en fejl i konfigurationen (R-22) følge med tilbage.
- **Databasen ruller ikke tilbage.** Migrationer køres ikke ved rollback. Forrige version kører mod det nye skema: V6 (expand) er ufarlig, V3/V5 ville ikke være det.
- **Første kørsel har intet rollback-vindue** (D4).
- **Healthchecks fanger kun det, de tjekker.** En version, der er healthy men funktionelt forkert, kræver disable (R-05) eller manuel rollback (R-23).
