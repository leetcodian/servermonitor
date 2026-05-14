param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptRoot
$publishRoot = Join-Path $repoRoot "publish"
$logRoot = Join-Path $repoRoot "run-logs"

$apiProject = Join-Path $repoRoot "api-dotnet\ServerMonitor.Api.csproj"
$webProject = Join-Path $repoRoot "web-dotnet\ServerMonitor.Web.csproj"
$workerProject = Join-Path $repoRoot "collector-dotnet\ServerMonitor.Worker.csproj"

$apiPublishDir = Join-Path $publishRoot "MiebachSupportToolBOL"
$webPublishDir = Join-Path $publishRoot "MiebachSupportToolApp"
$workerPublishDir = Join-Path $publishRoot "worker"

$apiOutLog = Join-Path $logRoot "api.out.log"
$apiErrLog = Join-Path $logRoot "api.err.log"
$webOutLog = Join-Path $logRoot "web.out.log"
$webErrLog = Join-Path $logRoot "web.err.log"
$workerOutLog = Join-Path $logRoot "worker-live-1s.out.log"
$workerErrLog = Join-Path $logRoot "worker-live-1s.err.log"

function Write-Step {
    param([string]$Message)
    Write-Host "==> $Message"
}

function Reset-LogFile {
    param([string]$Path)
    if (Test-Path $Path) {
        Remove-Item $Path -Force
    }
    New-Item -ItemType File -Path $Path -Force | Out-Null
}

function Get-ServerMonitorProcessIds {
    $processes = Get-CimInstance Win32_Process | Where-Object {
        $_.Name -in @("MiebachSupportToolBOL.exe", "MiebachSupportToolApp.exe", "ServerMonitor.Worker.exe")
    }

    $ids = [System.Collections.Generic.HashSet[int]]::new()
    foreach ($process in $processes) {
        $null = $ids.Add([int]$process.ProcessId)

        if ($process.ParentProcessId -gt 0) {
            $parent = Get-CimInstance Win32_Process -Filter "ProcessId = $($process.ParentProcessId)" -ErrorAction SilentlyContinue
            if ($null -ne $parent -and $parent.Name -eq "dotnet.exe") {
                $null = $ids.Add([int]$parent.ProcessId)
            }
        }
    }

    return @($ids)
}

function Wait-ForHttp {
    param(
        [string]$Url,
        [int]$Attempts = 25
    )

    for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 5
            if ($response.StatusCode -ge 200 -and $response.StatusCode -lt 500) {
                return $true
            }
        } catch {
        }

        Start-Sleep -Seconds 1
    }

    return $false
}

New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null

Write-Step "Building solution"
dotnet build (Join-Path $repoRoot "MiebachSupportTool.sln") -c $Configuration

Write-Step "Publishing API"
dotnet publish $apiProject -c $Configuration -o $apiPublishDir

Write-Step "Publishing Web"
dotnet publish $webProject -c $Configuration -o $webPublishDir

Write-Step "Publishing Worker"
dotnet publish $workerProject -c $Configuration -o $workerPublishDir

Write-Step "Stopping running ServerMonitor processes"
$runningIds = Get-ServerMonitorProcessIds
if ($runningIds.Count -gt 0) {
    Stop-Process -Id $runningIds -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 3
}

Write-Step "Resetting logs"
@($apiOutLog, $apiErrLog, $webOutLog, $webErrLog, $workerOutLog, $workerErrLog) | ForEach-Object {
    Reset-LogFile -Path $_
}

Write-Step "Starting API"
$apiProcess = Start-Process -FilePath (Join-Path $apiPublishDir "MiebachSupportToolBOL.exe") `
    -WorkingDirectory $apiPublishDir `
    -RedirectStandardOutput $apiOutLog `
    -RedirectStandardError $apiErrLog `
    -PassThru

Write-Step "Starting Web"
$webCommand = "$env:ASPNETCORE_URLS='http://localhost:5000'; & '$($webPublishDir.Replace("'", "''"))\\MiebachSupportToolApp.exe'"
$webProcess = Start-Process -FilePath "powershell.exe" `
    -ArgumentList @("-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", $webCommand) `
    -WorkingDirectory $webPublishDir `
    -RedirectStandardOutput $webOutLog `
    -RedirectStandardError $webErrLog `
    -PassThru

Write-Step "Starting Worker"
$workerProcess = Start-Process -FilePath (Join-Path $workerPublishDir "ServerMonitor.Worker.exe") `
    -WorkingDirectory $workerPublishDir `
    -RedirectStandardOutput $workerOutLog `
    -RedirectStandardError $workerErrLog `
    -PassThru

Write-Step "Waiting for API and Web health checks"
$apiHealthy = Wait-ForHttp -Url "http://localhost:4000/health"
$webHealthy = Wait-ForHttp -Url "http://localhost:5000"

$workerTail = if (Test-Path $workerOutLog) {
    (Get-Content $workerOutLog -ErrorAction SilentlyContinue | Select-Object -Last 5) -join [Environment]::NewLine
} else {
    ""
}

if (-not $apiHealthy) {
    throw "API did not become healthy on http://localhost:4000/health"
}

if (-not $webHealthy) {
    throw "Web did not become reachable on http://localhost:5000"
}

Write-Step "Deployment complete"
[pscustomobject]@{
    ApiProcessId = $apiProcess.Id
    WebProcessId = $webProcess.Id
    WorkerProcessId = $workerProcess.Id
    ApiHealthy = $apiHealthy
    WebHealthy = $webHealthy
    WorkerLogTail = $workerTail
} | Format-List
