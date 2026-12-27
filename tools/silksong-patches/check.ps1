# Compile the dual-screen patch sources the way the DEVICE will.
#
# The on-device build compiles tools/silksong-patches/src against the user's
# own depot, which is what lets this code call ToolItemManager or PlayerData as
# ordinary typed C# instead of by reflection. The catch is that a mistake in
# one of those calls is only discovered ~7 minutes later, on the phone, as a
# line in a log.
#
# This does the same compile locally in a few seconds. It is a CHECK, not a
# build: the assembly it produces is thrown away, because the device compiles
# the real one against the depot it already has.
#
# Usage:  pwsh tools/silksong-patches/check.ps1 -Depot <1.0.29980 ..._Data/Managed or ..._Data>
#
# Run it BARE. Do not pipe its output -- not `| Select-Object -Last 5`, not
# `| Select-String error`. It hangs, with no output, looking exactly like a
# slow compile, and leaves a dotnet behind that the next run then waits on.
# The reason is the one described further down against the build call itself:
# MSBuild writes to the console handle while a PowerShell pipeline is
# buffering, and the two deadlock. It already prints only four lines, so there
# is nothing worth filtering.
[CmdletBinding()]
param(
    # Explicit original Linux 1.0.29980 Managed directory (or its Data parent).
    [string]$Depot,
    # Unity's Android player assemblies, as fetched by `make player`.
    [string]$Player = "$env:USERPROFILE\.cache\silksong\unity-player\android\Variations\il2cpp\Managed",
    # Optional retained assembly for host-only weave validation.
    [string]$Output,
    # Explicit fresh compiler directory for retained host evidence.
    [string]$Work,
    [switch]$RetainArtifacts,
    [string]$ReceiptDirectory,
    [string]$RunToken
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$src  = Join-Path $PSScriptRoot 'src'
$sharedSrc = Join-Path $repo 'tools\shared-patches\src'

# Some game singleton accessors log an error as part of reporting that their
# scene object does not exist yet.  A catch block cannot suppress that log, so
# polling one from Update() turns an expected intro/loading state into a stream
# of false errors.  Keep the title-card lookup on Unity's quiet object scan.
$titleCardSource = Get-Content (Join-Path $sharedSrc 'DsFrame\DsTitleCard.cs') -Raw
if ($titleCardSource -match 'UIManager') {
    if ($titleCardSource -match 'var\s+ui\s*=\s*UIManager\.instance') {
        throw '[check] DsTitleCard must not poll UIManager.instance before the menu scene exists'
    }
    if ($titleCardSource -notmatch 'FindObjectsOfTypeAll<UIManager>') {
        throw '[check] DsTitleCard must locate UIManager through the quiet Unity object scan'
    }
}

if ([string]::IsNullOrWhiteSpace($Depot)) {
    throw 'Explicit -Depot is required: pass the original Linux 1.0.29980 Managed directory or its Data parent'
}
if (-not (Test-Path -LiteralPath $Depot -PathType Container)) {
    throw "Silksong Assembly-CSharp.dll is missing: depot directory $Depot"
}
$data = Get-Item -LiteralPath $Depot
$Depot = if ($data.Name -eq 'Managed') { $data.FullName } else { Join-Path $data.FullName 'Managed' }
$assembly = Join-Path $Depot 'Assembly-CSharp.dll'
if (-not (Test-Path -LiteralPath $assembly -PathType Leaf)) {
    throw "Silksong Assembly-CSharp.dll is missing: $assembly"
}

# This checker consumes ORIGINAL input, not the canonical death-bridge rewrite.
# Reuse only the existing named original-input pins; no caller-supplied authority.
$authorityPath = Join-Path $repo 'tools/bundle-surgery/BridgeSilksongNormalDeath.cs'
try {
    # Legitimate authority edits require an explicit reviewed update of this source-integrity pin.
    if ((Get-FileHash -LiteralPath $authorityPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne 'b69433bb776cedc1395d8948305d212c4cdcc542fe2db5f59bb85607a1fe4bda') {
        throw 'Trusted original-input authority bytes changed'
    }
    $authoritySource = Get-Content -LiteralPath $authorityPath -Raw
    $versionPins = [regex]::Matches($authoritySource, '(?m)^[ \t]*internal const string PINNED_GAME_VERSION = "([^"\r\n]*)";[ \t]*\r?$')
    $assemblyPins = [regex]::Matches($authoritySource, '(?m)^[ \t]*internal const string PINNED_ASSEMBLY_SHA256 = "([^"\r\n]*)";[ \t]*\r?$')
    if ($versionPins.Count -ne 1 -or $assemblyPins.Count -ne 1) {
        throw 'Expected exactly one of each named original-input pin'
    }
    $gameVersion = $versionPins[0].Groups[1].Value
    $expectedHash = $assemblyPins[0].Groups[1].Value
    if ($gameVersion -cne '1.0.29980' -or $expectedHash -cnotmatch '^[0-9a-f]{64}$') {
        throw 'Malformed original-input pin or wrong game version'
    }
} catch {
    throw "Silksong input authority is invalid: $authorityPath ($($_.Exception.Message))"
}
$actualHash = (Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualHash -cne $expectedHash) {
    throw "Silksong Assembly-CSharp.dll input identity mismatch for ${gameVersion}: $assembly (SHA256 $actualHash)"
}
if (-not (Test-Path (Join-Path $Player 'UnityEngine.CoreModule.dll'))) {
    Write-Error "No Android player assemblies at $Player. Run 'make player'."
}

# Repository-owned, authenticated Android members for this profile, not caller pins.
& python -B (Join-Path $repo 'tools/ci/verify_unity_player.py') --profile silksong --player $Player
if ($LASTEXITCODE -ne 0) {
    throw "Silksong Android Unity player input verification failed: $Player"
}

Write-Host "[check] depot:  $Depot"
Write-Host "[check] player: $Player"

$taskTempRoot = if ($env:DUALSOULS_TEMP_ROOT) {
    $env:DUALSOULS_TEMP_ROOT
} elseif (Test-Path -LiteralPath 'D:\Temp' -PathType Container) {
    'D:\Temp'
} else {
    [System.IO.Path]::GetTempPath()
}
if (-not $Work) {
    $Work = Join-Path $taskTempRoot ("dualsouls-patch-check-{0}" -f [Guid]::NewGuid().ToString('N'))
}
$work = [System.IO.Path]::GetFullPath($Work)
if (Test-Path -LiteralPath $work) {
    throw "Refusing to overwrite existing patch-check work: $work"
}
New-Item -ItemType Directory -Path $work | Out-Null

try {
$sources = @($src, $sharedSrc) |
           Where-Object { Test-Path $_ } |
           ForEach-Object { Get-ChildItem $_ -Recurse -Filter *.cs } |
           ForEach-Object { "    <Compile Include=`"$($_.FullName)`" />" }

# Engine assemblies from the Android player, game assemblies from the depot --
# the same split PackageCompiler.patchReferences uses on the device. netstandard
# comes from the depot because Unity's engine assemblies are built against it.
$engine = @(
    'UnityEngine.CoreModule','UnityEngine.InputLegacyModule','UnityEngine.UIModule',
    'UnityEngine.TextRenderingModule','UnityEngine.IMGUIModule','UnityEngine.AndroidJNIModule',
    'UnityEngine.Physics2DModule','UnityEngine.AnimationModule','UnityEngine.ParticleSystemModule',
    'UnityEngine.AudioModule','UnityEngine.UnityWebRequestModule','UnityEngine.ImageConversionModule',
    'UnityEngine.ScreenCaptureModule','UnityEngine.JSONSerializeModule','UnityEngine.SpriteMaskModule',
    'UnityEngine.TilemapModule','UnityEngine.VideoModule','UnityEngine.AssetBundleModule',
    'UnityEngine.InputModule'
) | ForEach-Object {
    $p = Join-Path $Player "$_.dll"
    if (Test-Path $p) { "    <Reference Include=`"$_`"><HintPath>$p</HintPath><Private>false</Private></Reference>" }
}

$game = @(
    'Assembly-CSharp','Assembly-CSharp-firstpass','UnityEngine.UI','Unity.InputSystem',
    'Unity.TextMeshPro','TeamCherry.Localization','TeamCherry.SharedUtils',
    'TeamCherry.NestedFadeGroup','TeamCherry.TK2D','TeamCherry.Cinematics','PlayMaker',
    'Newtonsoft.Json'
) | ForEach-Object {
    $p = Join-Path $Depot "$_.dll"
    if (Test-Path $p) { "    <Reference Include=`"$_`"><HintPath>$p</HintPath><Private>false</Private></Reference>" }
}
# Deliberately NOT the depot's netstandard.dll. It type-forwards to mscorlib,
# which the SDK does not supply, and the two together make System.Object
# resolve in a cycle -- ~2000 errors that all look like the class library is
# missing. On the device the class library comes from Unity's unityaot profile
# and the depot facade forwards into it; here the SDK's netstandard2.1
# reference pack plays the same role, so the facade is redundant.

@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <DefineConstants>UNITY_ANDROID;ENABLE_INPUT_SYSTEM</DefineConstants>
    <AssemblyName>SilksongPatches</AssemblyName>
    <Nullable>disable</Nullable>
    <NoWarn>0169;0414;0649;0108;0114;0436</NoWarn>
    <DisableImplicitNamespaceImports>true</DisableImplicitNamespaceImports>
  </PropertyGroup>
  <ItemGroup>
$($sources -join "`n")
  </ItemGroup>
  <ItemGroup>
$($engine -join "`n")
$($game -join "`n")
  </ItemGroup>
</Project>
"@ | Set-Content (Join-Path $work 'PatchCheck.csproj')

Write-Host "[check] compiling $($sources.Count) source(s)..."

# dotnet's output goes to a FILE, not through the PowerShell pipeline.
#
# Piping it instead (`& dotnet ... 2>&1 | Select-String`) deadlocks
# intermittently: MSBuild writes to the console handle while the pipeline is
# buffering, and the whole thing stops with no output at all -- which looks
# exactly like a slow compile and wasted several minutes before it was
# understood.
#
# The other two flags are there for the same reason, and both are about
# processes that outlive the build:
#   -nodeReuse:false          MSBuild otherwise leaves workers alive holding a
#                             lock on the work directory, so the NEXT run hangs.
#   -p:UseSharedCompilation=false
#                             Roslyn otherwise starts a persistent compiler
#                             server (VBCSCompiler) and reuses it; when one is
#                             left in a bad state -- easy to do when a run is
#                             interrupted -- every later build waits on it
#                             forever. A throwaway compile gains nothing from
#                             either daemon.

if ($ReceiptDirectory) {
    if (-not $RetainArtifacts -or -not $RunToken -or (Test-Path -LiteralPath $ReceiptDirectory)) {
        throw 'Receipt mode requires a fresh directory, run token and retained artifacts'
    }
    New-Item -ItemType Directory -Path $ReceiptDirectory | Out-Null
}
$log = Join-Path $work 'build.log'
if ($ReceiptDirectory) {
    & python -B (Join-Path $repo 'tools/ci/compile_receipt.py') run-build --repo $repo `
        --directory (Join-Path $ReceiptDirectory 'patch') --run-token $RunToken -- `
        build (Join-Path $work 'PatchCheck.csproj') -c Release -o (Join-Path $work 'bin') `
        --nologo -v quiet '-nodeReuse:false' '-p:UseSharedCompilation=false'
    $exitCode = $LASTEXITCODE
    $receiptLog = Join-Path $ReceiptDirectory 'patch/process/stdout.log'
    if (Test-Path -LiteralPath $receiptLog) { Copy-Item -LiteralPath $receiptLog -Destination $log }
    $receiptError = Join-Path $ReceiptDirectory 'patch/process/stderr.log'
    if (Test-Path -LiteralPath $receiptError) {
        Copy-Item -LiteralPath $receiptError -Destination "$log.err"
    }
} else {
$proc = Start-Process dotnet `
    -ArgumentList 'build', (Join-Path $work 'PatchCheck.csproj'),
                  '-c', 'Release', '-o', (Join-Path $work 'bin'),
                  '--nologo', '-v', 'quiet', '-nodeReuse:false',
                  '-p:UseSharedCompilation=false' `
    -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"

# Windows PowerShell 5.1 lazily opens the process handle. A short-lived child can
# exit before WaitForExit observes it, leaving ExitCode null unless the handle is
# acquired while the child is still live.
$null = $proc.Handle
$proc.WaitForExit()
$exitCode = $proc.ExitCode
}

$out = @()
foreach ($f in @($log, "$log.err")) {
    if (Test-Path $f) { $out += Get-Content $f -ErrorAction SilentlyContinue }
}

# The compiler's own exit code decides, not a text search.
#
# This used to grep the log for 'error ', which PowerShell matches
# case-INSENSITIVELY and as a bare substring. On any machine with an
# authenticated NuGet feed configured, the restore prints lines like
# "warning : Error Message: IncorrectConfiguration" from the credential
# provider -- and a hundred of those turned a build that had reported
# "Build succeeded. 0 Error(s)" into "[check] FAILED (114 error(s))".
#
# The diagnostics are still printed, matched on MSBuild's actual format
# (`...: error CS1234: ...`), which needs an error CODE after the keyword and
# so cannot be satisfied by prose containing the word.
$diagnostics = $out | Select-String -Pattern ':\s+error\s+[A-Za-z]+[0-9]+' -CaseSensitive
if ($exitCode -ne 0) {
    if ($diagnostics) {
        $diagnostics | Select-Object -First 30 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    } else {
        # Failed without a recognisable diagnostic: show the tail, or the
        # failure is invisible.
        $out | Select-Object -Last 30 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    }
    throw "[check] FAILED (dotnet build exit $exitCode, $($diagnostics.Count) diagnostic(s))"
}
Write-Host "[check] OK - $($sources.Count) sources compile against the depot" -ForegroundColor Green
if ($Output) {
    $outputPath = [System.IO.Path]::GetFullPath($Output)
    $outputDirectory = Split-Path -Parent $outputPath
    if ($outputDirectory) { New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null }
    Copy-Item -LiteralPath (Join-Path $work 'bin\SilksongPatches.dll') -Destination $outputPath -Force
    Write-Host "[check] retained: $outputPath"
}

# The entry-point list is hand-written (a player does not scan for
# [RuntimeInitializeOnLoadMethod]), so an entry point that is added to a .cs
# file and not to entrypoints.json is silently never called. Printing the count
# beside a successful compile is a cheap reminder that the two are separate.
$ep = Join-Path $PSScriptRoot 'entrypoints.json'
if (Test-Path $ep) {
    $count = (Get-Content $ep -Raw | ConvertFrom-Json).entryPoints.Count
    Write-Host "[check] entry points: $count"
}
} finally {
    if ($RetainArtifacts) {
        Write-Host "[check] retained compiler artifacts: $work"
    } else {
        $resolvedRoot = [System.IO.Path]::GetFullPath($taskTempRoot).TrimEnd('\', '/')
        $resolvedWork = [System.IO.Path]::GetFullPath($work)
        $ownedPrefix = $resolvedRoot + [System.IO.Path]::DirectorySeparatorChar
        if (-not $resolvedWork.StartsWith($ownedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to clean work directory outside task temp root: $resolvedWork"
        }
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force -ErrorAction SilentlyContinue
    }
}
