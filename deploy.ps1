# Builds DriftPhysicsV and copies it to the game folders in GameDir.props: GameDir, then EnhancedGameDir if set.
# Usage: .\deploy.ps1 [-LegacyOnly] [-EnhancedOnly]

param(
    [switch]$LegacyOnly,
    [switch]$EnhancedOnly
)

Push-Location (Join-Path $PSScriptRoot "DriftPhysicsV")
try {
    if ($LegacyOnly) {
        dotnet build -c Release -t:Deploy
    }
    elseif ($EnhancedOnly) {
        dotnet build -c Release -t:Deploy -p:Edition=Enhanced
    }
    else {
        dotnet build -c Release -t:DeployAll
    }
    if ($LASTEXITCODE -ne 0) { throw "Deploy failed" }
}
finally {
    Pop-Location
}
