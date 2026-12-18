# Starts the whole simulator: ZP200 host first, then the register, then the Management Console.
# Run from the repo folder:  .\run-sim.ps1
# Optional: .\run-sim.ps1 -ApprovalRate 90

param(
    [int]$ApprovalRate = 50
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

Write-Host "Building..."
dotnet build "$root\POS-SIM.sln" --configuration Debug --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed. Scroll up for the error." }

Write-Host "Starting ZP200 host (approval rate $ApprovalRate%)..."
$env:ZP200_APPROVAL_RATE = "$ApprovalRate"
Start-Process dotnet -ArgumentList "run --no-build --project `"$root\ZP200`""

# Give the host a moment to open its port so the first sale doesn't go offline.
Start-Sleep -Seconds 2

Write-Host "Starting register (PIN 0000)..."
Start-Process dotnet -ArgumentList "run --no-build --project `"$root\POS-SIM`""

Start-Sleep -Seconds 2

Write-Host "Starting Management Console..."
Start-Process dotnet -ArgumentList "run --no-build --project `"$root\POS.Management`""

Write-Host "All three are up. Close the windows when you're done."
