# Starts PostgreSQL, the simulator and the API for local development. Then run "npm run dev" in src/web.
# Usage: powershell -ExecutionPolicy Bypass -File scripts/start-dev.ps1
# These passwords are only for the local database, which other computers cannot reach.
$root = Split-Path $PSScriptRoot
$env:POSTGRES_PASSWORD = "local-development"
$env:POSTGRES_PORT = "5433"
docker compose -f (Join-Path $root "docker-compose.yml") up -d --wait postgres
if ($LASTEXITCODE -ne 0) { Write-Host "PostgreSQL did not start. Open Docker Desktop and try again."; exit 1 }

$env:ConnectionStrings__WorkflowDatabase = "Host=127.0.0.1;Port=5433;Database=workflow_engine;Username=workflow_engine;Password=local-development"
$env:Accounts__0__Username = "editor"; $env:Accounts__0__Password = "Editor-2026!"; $env:Accounts__0__Role = "Editor"
$env:Accounts__1__Username = "reader"; $env:Accounts__1__Password = "Reader-2026!"; $env:Accounts__1__Role = "Reader"
$env:IntegrationKey = "local-integration-key"

# Prefer the SDK installed for the current user.
$dotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (Test-Path $dotnet) { $env:DOTNET_ROOT = Split-Path $dotnet } else { $dotnet = "dotnet" }
Push-Location $root
try {
    & $dotnet build
    if ($LASTEXITCODE -ne 0) { exit 1 }
    $simulator = Start-Process $dotnet "run --no-build --project src/WorkflowEngine.Simulator -- --urls http://localhost:5090" -NoNewWindow -PassThru
    & $dotnet run --no-build --project src/WorkflowEngine.Api -- --urls http://localhost:5080
} finally {
    if ($simulator -and -not $simulator.HasExited) { taskkill /T /F /PID $simulator.Id | Out-Null }
    Pop-Location
}
