param([Parameter(Mandatory=$true)][string]$Cache, [Parameter(Mandatory=$true)][string]$Destination,
    [switch]$Checks, [string]$ChecksFolder)
$ErrorActionPreference = 'Stop'
$loader = Join-Path $Cache 'MelonLoader.x64.zip'
$runtime = Join-Path $Cache 'runtime6.zip'
$mod = Join-Path $PSScriptRoot '..\src\bin\Release\net6.0\ScheduleI.MultiplayerFix.dll'
$binary = [System.IO.File]::ReadAllBytes($mod)
if ([Text.Encoding]::ASCII.GetString($binary).Contains('RSDS') -or
    [Text.Encoding]::ASCII.GetString($binary) -match '(?i)[a-z]:[\\/]Users[\\/]') {
    throw 'Build metadata may expose local paths. Rebuild the mod in Release mode before packaging.'
}
if (!(Test-Path $loader)) {
    Invoke-WebRequest 'https://github.com/LavaGang/MelonLoader/releases/download/v0.7.5/MelonLoader.x64.zip' -OutFile $loader
}
if (!(Test-Path $runtime)) {
    Invoke-WebRequest 'https://builds.dotnet.microsoft.com/dotnet/Runtime/6.0.36/dotnet-runtime-6.0.36-win-x64.zip' -OutFile $runtime
}
if ((Get-FileHash $loader).Hash -ne 'D9907A43F57B8301E5564273E06C143B2ACFF10DF1DFA3722F07EF7AD628E9FC') { throw 'Loader checksum mismatch' }
if ((Get-FileHash $runtime -Algorithm SHA512).Hash -ne '935DB5C6CEE19F2C016E67168BFAE7B491044735DE76C673ABB3B125DD325FD5E779D7EFE12BA80178D46689AE70A25E558A3FA846417D44C5F4CA256E7F4BF2') { throw 'Runtime checksum mismatch' }
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$options = '/nologo', '/platform:x64', '/codepage:65001', '/optimize+', '/r:System.IO.Compression.dll',
    "/resource:$loader,loader", "/resource:$runtime,runtime", "/resource:$mod,fix"
$sources = "$PSScriptRoot\GameSetup.cs", "$PSScriptRoot\Window.cs"
if ($Checks) {
    # The checks install into synthetic game folders below this folder and delete them afterwards.
    if (!$ChecksFolder) { throw 'Name an empty folder with -ChecksFolder' }
    if ((Test-Path $ChecksFolder) -and (Get-ChildItem $ChecksFolder -Force)) { throw 'The checks folder is not empty' }
    New-Item -ItemType Directory -Force $ChecksFolder | Out-Null
    $program = Join-Path (Resolve-Path $ChecksFolder).ProviderPath 'InstallerChecks.exe'
    & $compiler /target:exe /main:ScheduleSetup.InstallerChecks @options "/out:$program" @sources "$PSScriptRoot\InstallerChecks.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Checks build failed' }
    & $program (Split-Path $program)
    if ($LASTEXITCODE -ne 0) { throw 'Installer checks failed' }
    Remove-Item $program
}
& $compiler /target:winexe @options "/out:$Destination" @sources
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
