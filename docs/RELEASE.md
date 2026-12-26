# Sprint 13 · Local release candidate

Proposed version **1.0.0-rc.1**. This build is for a local demonstration with disposable accounts and simulated settlement. No tag, upload or deployment is part of preparation.

## Reproduce the checks

Start with the [build and regression commands](../README.md#run-locally). Use a trusted localhost certificate. On Windows, if Node needs the public certificate, export it without a password or private key. Keep the file under the ignored local directory.

```powershell
New-Item -ItemType Directory -Force .local | Out-Null
dotnet dev-certs https --export-path .local/localhost-public.pem --format PEM
$env:NODE_EXTRA_CA_CERTS = (Resolve-Path .local/localhost-public.pem).Path
npm.cmd ci --prefix tests/Browser --ignore-scripts
node tools/dev.mjs --browser
node tools/trace-smoke.mjs
node load/verify.mjs
npm.cmd audit --prefix tests/Browser
npm.cmd audit --prefix tests/ReservationRace
dotnet package list --project Dropline.sln --vulnerable --include-transitive
```

Use installed Chrome or set `DROPLINE_BROWSER` to `msedge`. The [browser test](../tests/Browser/run.mjs) launches a temporary profile. It checks keyboard navigation, overflow at 320, 390 and 1360 pixels, account creation, agent panels, hold restoration, cancellation and checkout. It intercepts a successful response to exercise retry and mocks a sold-out catalog at the end. Screenshots stay under `.local/release-preview`. Review any screenshot before sharing it.

For fresh traffic and recovery tests follow the [k6 instructions](LOADTEST.md). Run launchers separately. The [Ollama preview](LOCAL-AI.md) requires a running local model server. See [evidence](EVIDENCE.md) for the scope of each run.

## Demonstrate the candidate

1. Run `node tools/dev.mjs`. Open the [store](https://localhost:7186/) and show the live and upcoming releases.
2. Use a synthetic account to join Ridge Runner. Reserve a pair, reload to restore the hold and cancel it.
3. Reserve again, simulate checkout and wait for fulfillment. Use the [trace check](OPERATIONS.md) to explain how checkout reaches the worker.
4. Sign out and stop the launcher. Keep credentials, local logs and dashboard links out of recordings.

## Package and recover

Publish into a fresh directory after the build. Stop if a command fails.

```powershell
foreach ($service in 'Api','Worker') {
  $dir = $service.ToLowerInvariant()
  dotnet publish src/Dropline.$service -c Release --no-restore -o .local/rc13-package/$dir -warnaserror -m:1 -p:Version=1.0.0-rc.1 -p:DebugType=None -p:DebugSymbols=false -p:IncludeSourceRevisionInInformationalVersion=false -p:UseAppHost=false
  if ($LASTEXITCODE) { throw 'Publish failed' }
}
node tools/check-package.mjs .local/rc13-package
if ($LASTEXITCODE) { throw 'Package layout failed' }
Compress-Archive -Path .local/rc13-package/* -DestinationPath .local/Dropline-1.0.0-rc.1.zip
Get-FileHash .local/Dropline-1.0.0-rc.1.zip
```

The ZIP contains framework-dependent API and worker files. Supply the .NET 10 ASP.NET Core runtime, migrated PostgreSQL, Redis, HTTPS and separate runtime configuration. The source launcher is the simplest demo path. It runs the Debug build. The package check validates layout only.

Sprint 13 adds no database migration. For local recovery, stop both processes and restart the previous compatible build with fresh disposable services. This discards demo data. Never point the launcher at persistent data. Review [open security risks](SECURITY.md), manually test assistive technology and verify the target runtime before any public deployment.

## Known AI limitation

The default backend returned malformed JSON during verification. Use the [CPU fallback](LOCAL-AI.md) for the optional demo. It passed the preview smoke test but matched only 28 of 35 synthetic product terms. Review every suggested item. The standard shopper flow works without a model.
