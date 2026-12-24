$ErrorActionPreference = "Stop"

function Get-CommandPath {
    param([string]$Name)

    $command = Get-Command $Name -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    return $null
}

$nodePath = Get-CommandPath "node"
$npmPath = Get-CommandPath "npm"

if (-not $nodePath -or -not $npmPath) {
    if (-not (Get-CommandPath "winget")) {
        throw "Node.js/npm are not installed and winget is unavailable. Install Node.js LTS from https://nodejs.org/, restart PowerShell, and run this script again."
    }

    Write-Host "Installing Node.js LTS, which includes npm..."
    winget install --id OpenJS.NodeJS.LTS --exact --source winget --accept-source-agreements --accept-package-agreements
    if ($LASTEXITCODE -ne 0) {
        throw "Node.js LTS installation failed with exit code $LASTEXITCODE."
    }

    $env:Path = "$([Environment]::GetEnvironmentVariable('Path', 'Machine'));$([Environment]::GetEnvironmentVariable('Path', 'User'))"
    $nodePath = Get-CommandPath "node"
    $npmPath = Get-CommandPath "npm"
}

if (-not $nodePath -or -not $npmPath) {
    throw "Node.js/npm was installed, but is not available in the current PowerShell session. Close and reopen PowerShell, then run this script again."
}

Write-Host "Node.js: $(node --version)"
Write-Host "npm: $(npm --version)"
Write-Host "Installing TypeScript dependencies..."
Set-Location -LiteralPath $PSScriptRoot
npm install --no-audit --no-fund
if ($LASTEXITCODE -ne 0) {
    throw "TypeScript dependency installation failed with exit code $LASTEXITCODE."
}

Write-Host "TypeScript dependencies installed successfully."
