[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$OutputDirectory = '',
    [switch]$SelfContained
)

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectPath = Join-Path $repoRoot 'src\LoopWall.App\LoopWall.App.csproj'
if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "LoopWall project was not found at $projectPath"
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot "artifacts\LoopWall-win-x64-$($Configuration.ToLowerInvariant())"
}

$publishDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$zipPath = "$publishDirectory.zip"
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

$publishArguments = @(
    'publish', $projectPath,
    '-c', $Configuration,
    '-p:Platform=x64',
    '-p:RuntimeIdentifier=win-x64',
    '-p:PublishSingleFile=false',
    '-p:PublishReadyToRun=false',
    "-p:PublishDir=$publishDirectory\"
)

if ($SelfContained) {
    $publishArguments += '-p:SelfContained=true'
} else {
    $publishArguments += '-p:SelfContained=false'
}

Write-Host "Publishing LoopWall x64 to $publishDirectory"
& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$requiredFiles = @('LoopWall.exe', 'LoopWall.dll', 'LoopWall.Engine.dll')
$missingFiles = @($requiredFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $publishDirectory $_)) })
if ($missingFiles.Count -gt 0) {
    throw "Publish output is missing: $($missingFiles -join ', ')"
}

if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
Compress-Archive -Path (Join-Path $publishDirectory '*') -DestinationPath $zipPath -Force

Write-Host "Publish verification passed."
Write-Host "Folder: $publishDirectory"
Write-Host "Zip:    $zipPath"
