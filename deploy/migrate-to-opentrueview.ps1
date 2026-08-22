<#
.SYNOPSIS
  Move a CamWatch installation onto its new name, Open True View.

.DESCRIPTION
  CamWatch was renamed to Open True View. The code moved in one commit; an *installed* site does
  not move with it, and the failure if nobody moves it is quiet in the way this project keeps
  recording: a renamed build resolves C:\ProgramData\OpenTrueView\opentrueview.json, finds
  nothing, concludes the site is new, and offers to create a first administrator on a site that
  already has one. Nothing looks broken. Nothing is red.

  So this is one ordered script rather than a list of steps in a document, because the ordering is
  the whole difficulty: the config, the footage, the binaries and the two boot entries all name
  each other, and a site left half-moved records nothing while looking installed.

  DRY RUN BY DEFAULT. Pass -Apply to act - the same convention retention, config tune,
  config reset and autostart all follow, and for a sharper reason: this one stops a recorder and
  moves an evidence archive.

.PARAMETER Staging
  A directory holding an already-published, already-verified Open True View. Deliberately not a
  publish done from inside this script: the elevated step should only ever copy bits somebody has
  already run the self-test against, which is the same reasoning that made the last install move
  a copy rather than a fresh build.

.NOTES
  Needs an elevated console, for three reasons and no others: C:\Program Files is not writable
  otherwise, and neither of the two scheduled tasks can be read or deleted from a standard token -
  a query refused for permission is NOT the same as a task that is not there, which this project
  has already misread once.
#>

[CmdletBinding()]
param(
    [switch] $Apply,
    [Parameter(Mandatory = $true)] [string] $Staging
)

$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------------------------
# What is moving. Every one of these is named in the others, which is why the order below matters.
# ---------------------------------------------------------------------------------------------
$OldInstall = 'C:\Program Files\CamWatch'
$NewInstall = 'C:\Program Files\OpenTrueView'
$OldData    = 'C:\ProgramData\CamWatch'
$NewData    = 'C:\ProgramData\OpenTrueView'
$OldFootage = 'V:\CamWatch'
$NewFootage = 'V:\OpenTrueView'
$OldTasks   = @('CamWatch recorder', 'CamWatch web')
$NewConfig  = Join-Path $NewData 'opentrueview.json'

$script:steps = 0
function Step($text) { $script:steps++; Write-Host ''; Write-Host ("[{0}] {1}" -f $script:steps, $text) -ForegroundColor Cyan }
function Note($text) { Write-Host ("      {0}" -f $text) -ForegroundColor DarkGray }
function Good($text) { Write-Host ("      {0}" -f $text) -ForegroundColor Green }
function Warn($text) { Write-Host ("  !   {0}" -f $text) -ForegroundColor Yellow }
function Die($text)  { Write-Host ''; Write-Host ("ABORTED: {0}" -f $text) -ForegroundColor Red; exit 1 }

# Runs a command only when -Apply was given; otherwise says what it would have done.
function Act($what, [scriptblock] $do) {
    if ($Apply) { Note $what; & $do }
    else { Write-Host ("      would: {0}" -f $what) -ForegroundColor DarkYellow }
}

Write-Host ''
Write-Host '  CamWatch  ->  Open True View' -ForegroundColor White
if (-not $Apply) { Write-Host '  DRY RUN - nothing is changed. Re-run with -Apply to act.' -ForegroundColor Yellow }

# =============================================================================================
# Preconditions. Everything that can be checked is checked BEFORE the recorder is stopped, so a
# site that cannot be migrated never stops recording in order to find that out.
# =============================================================================================
Step 'Checking preconditions'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$elevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($elevated) { Good ("elevated, as {0}" -f $identity.Name) }
elseif ($Apply) {
    Die 'This needs an elevated console: C:\Program Files is not writable otherwise, and the two boot tasks cannot be read or deleted from a standard token.'
}
else {
    # A dry run is worth having from an ordinary console - it is how somebody reads the plan
    # before deciding to run it. Two of the checks below genuinely cannot answer from here, and
    # they say so rather than guessing: a task query refused for permission means "cannot tell",
    # never "not installed", and reading it the other way once reported a working boot entry as
    # absent.
    Warn ("not elevated, as {0} - this is a preview only, and -Apply would refuse" -f $identity.Name)
}

if (-not (Test-Path $Staging))    { Die ("the staged build is not at {0}" -f $Staging) }
if (-not (Test-Path $OldData))    { Die ("the existing config is not at {0}" -f $OldData) }
if (-not (Test-Path $OldFootage)) { Die ("the footage is not at {0}" -f $OldFootage) }

# The staged build has to be complete before anything stops. A published web app whose wwwroot did
# not come with it starts, binds its port and answers 404 for every page - which is why the app
# refuses to start without it, and why that refusal must not be discovered at three in the morning.
foreach ($needed in @('OpenTrueView.Probe.exe', 'OpenTrueView.Web.exe', 'wwwroot\login.html')) {
    if (-not (Test-Path (Join-Path $Staging $needed))) {
        Die ("the staged build has no {0} - publish both projects to {1} first" -f $needed, $Staging)
    }
}
Good 'staged build has both apphosts and its pages'

# An install directory must contain NO config. Config resolution is three ordered rules, and a
# scheduled task cannot set an environment variable - so the only way an entry can pin the
# installed config is for rule 2, "a config beside the working directory", to find nothing.
if (Test-Path (Join-Path $Staging 'opentrueview.json')) {
    Die 'the staged build contains an opentrueview.json. An installed copy must not: a task pins its config by having rule 2 fall through, and this would silently aim the recorder at that file instead.'
}
Good 'no config inside the staged build, so the installed path is what a task will resolve'

foreach ($dest in @($NewInstall, $NewData, $NewFootage)) {
    if (Test-Path $dest) { Die ("{0} already exists. Migrating onto it would merge two sites; move it aside and re-run." -f $dest) }
}
Good 'none of the three destinations exists yet'

# Same volume means the footage move is a rename - a metadata operation - rather than a copy of
# roughly a hundred gigabytes. Worth proving rather than assuming, because the difference between
# the two is seconds against an hour with the property unrecorded throughout.
if ((Split-Path -Qualifier $OldFootage) -ne (Split-Path -Qualifier $NewFootage)) {
    Die 'the footage source and destination are on different volumes, which would be a copy rather than a rename'
}
$clipDirs = @(Get-ChildItem -Path $OldFootage -Directory -ErrorAction SilentlyContinue).Count
Good ("footage move is a same-volume rename; {0} camera folder(s) under {1}" -f $clipDirs, $OldFootage)

# The certificate is machine-scope DPAPI and names this host, not this path, so moving it must not
# change its fingerprint. Captured here so the end of the script can prove that rather than hope.
$oldExe = Join-Path $OldInstall 'CamWatch.Probe.exe'
$fingerprintBefore = $null
if (Test-Path $oldExe) {
    $certOut = & $oldExe cert 2>&1 | Out-String
    if ($certOut -match 'SHA-256\s+([0-9A-Fa-f:]{20,})') { $fingerprintBefore = $Matches[1] }
}
if ($fingerprintBefore) { Good ("certificate fingerprint now: {0}..." -f $fingerprintBefore.Substring(0, 29)) }
else { Warn 'could not read the current certificate fingerprint, so it cannot be compared afterwards' }

if (-not $Apply) {
    Write-Host ''
    Write-Host '  Everything below would run in this order. Re-run with -Apply.' -ForegroundColor Yellow
}

# =============================================================================================
# Stop. From here until the entries are reinstalled, this property is not being recorded - so
# everything between is a step that has to happen, and none of it is a check that could have run
# earlier.
# =============================================================================================
Step 'Stopping the recorder cleanly'
Note 'A kill is not acceptable here: an open clip can be ten minutes long, and its sidecar - which'
Note 'records where the trigger fell inside the file - is written when the clip closes. A hard stop'
Note 'during an earlier migration left seven clips with no index entry.'

if ($Apply) {
    $beatPath = Join-Path $OldData 'recorder.json'
    if (Test-Path $beatPath) {
        Set-Content -Path (Join-Path $OldData 'recorder.stop') -Value '' -Encoding utf8
        $waited = 0
        while ((Test-Path $beatPath) -and $waited -lt 120) { Start-Sleep -Seconds 2; $waited += 2 }
        if (Test-Path $beatPath) {
            Die 'the recorder did not stop within two minutes. It is still running and nothing has been moved. Do not kill it - find out why it is not closing its clips first.'
        }
        Good ("recorder stopped cleanly in about {0}s, closing and indexing any open clip" -f $waited)
    }
    else { Good 'no recorder heartbeat, so nothing was running' }
}
else { Write-Host '      would: put down recorder.stop and wait for the heartbeat to go' -ForegroundColor DarkYellow }

Step 'Removing the two old boot entries'
Note 'Before the moves, so nothing restarts a CamWatch process onto paths that are about to vanish.'
foreach ($t in $OldTasks) {
    Act ("end and delete scheduled task '{0}'" -f $t) {
        schtasks /end /tn $t 2>&1 | Out-Null
        schtasks /delete /tn $t /f 2>&1 | Out-Null
    }
}

Step 'Stopping the web app'
Act 'stop any remaining CamWatch.Web / CamWatch.Probe process' {
    Get-Process -Name 'CamWatch.Web', 'CamWatch.Probe' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}

# =============================================================================================
# Move. Renames, all of them, so each is reversible by renaming back.
# =============================================================================================
Step 'Moving the config, accounts, certificate and logs'
Note 'These files resolve BESIDE the config rather than by paths of their own, which is what lets'
Note 'one directory rename carry the accounts, the certificate, the event log, the clock history'
Note 'and the decode verdict along with it.'
Act ("{0}  ->  {1}" -f $OldData, $NewData) { Move-Item -Path $OldData -Destination $NewData }
Act 'rename camwatch.json and its backups to opentrueview.json' {
    Get-ChildItem -Path $NewData -Filter 'camwatch.json*' | ForEach-Object {
        Rename-Item -Path $_.FullName -NewName ($_.Name -replace '^camwatch\.json', 'opentrueview.json')
    }
    Remove-Item -Path (Join-Path $NewData 'recorder.stop') -ErrorAction SilentlyContinue
}

Step 'Moving the footage'
Note 'A rename on one volume, so the clips, their sidecars, their thumbnails and every legal-hold'
Note 'marker move together and instantly. Clip ids are relative to the root, so none of them change.'
Act ("{0}  ->  {1}" -f $OldFootage, $NewFootage) { Move-Item -Path $OldFootage -Destination $NewFootage }

Step 'Installing the new build'
Act ("copy the staged build to {0}" -f $NewInstall) {
    New-Item -ItemType Directory -Path $NewInstall -Force | Out-Null
    Copy-Item -Path (Join-Path $Staging '*') -Destination $NewInstall -Recurse -Force
}

$newExe = Join-Path $NewInstall 'OpenTrueView.Probe.exe'

Step 'Pointing storage.root at the footage where it now is'
Note 'The one setting that has to be edited rather than moved, because it holds an absolute path.'
Act ("storage.root = {0}" -f $NewFootage) {
    $env:OPENTRUEVIEW_CONFIG = $NewConfig
    & $newExe config set storage.root $NewFootage | Out-Null
}

Step 'Letting SYSTEM read the account store and the private key'
Note 'Both boot entries run as SYSTEM, which is neither the owner nor an Administrator. Without'
Note 'this the web app starts, finds no accounts it can read, and offers to create a first'
Note 'administrator on a site that already has one.'
Act 'autostart --grant-system' {
    $env:OPENTRUEVIEW_CONFIG = $NewConfig
    & $newExe autostart --grant-system | Out-Null
}

Step 'Installing the two boot entries under the new name'
Note 'Run from the new install, because an entry is built from the executable beside it - and a'
Note 'scheduled task stores an ABSOLUTE path, which is how an earlier move left one naming a'
Note 'directory that no longer existed while Task Scheduler still called the task healthy.'
Act 'autostart --install' { Push-Location $NewInstall; & $newExe autostart --install | Out-Null; Pop-Location }
Act 'autostart --web --install' { Push-Location $NewInstall; & $newExe autostart --web --install | Out-Null; Pop-Location }

Step 'Starting both'
Act 'schtasks /run for the recorder and the web app' {
    schtasks /run /tn 'OpenTrueView recorder' 2>&1 | Out-Null
    schtasks /run /tn 'OpenTrueView web' 2>&1 | Out-Null
    Start-Sleep -Seconds 25
}

# =============================================================================================
# Verify. Measured, not assumed - "arming is not detecting" cost this site six cameras for six
# hours, and it was signed off by a check that could not tell the difference.
# =============================================================================================
Step 'Verifying'
if (-not $Apply) {
    Write-Host '      would: check the heartbeat, the cameras, the pages and the fingerprint' -ForegroundColor DarkYellow
    Write-Host ''
    exit 0
}

$env:OPENTRUEVIEW_CONFIG = $NewConfig
$ok = $true

$beatPath = Join-Path $NewData 'recorder.json'
if (Test-Path $beatPath) {
    $beat = Get-Content $beatPath -Raw | ConvertFrom-Json
    $armed = @($beat.Cameras | Where-Object { $_.Watching }).Count
    $blind = @($beat.Cameras | Where-Object { $_.Detecting -eq $false }).Count
    Good ("recorder running as pid {0}, {1} of {2} cameras armed" -f $beat.Pid, $armed, @($beat.Cameras).Count)
    if ($armed -lt @($beat.Cameras).Count) { Warn 'not every camera armed - check the recorder log'; $ok = $false }
    # This build reports Detecting, which the one being replaced did not. Armed is not detecting.
    if ($blind -gt 0) {
        Warn ("{0} camera(s) are armed and CANNOT detect - FFmpeg is probably not resolvable by SYSTEM" -f $blind)
        $ok = $false
    }
    else { Good 'every armed camera can also detect' }
}
else { Warn 'no heartbeat - the recorder did not start'; $ok = $false }

try {
    $session = Invoke-RestMethod -Uri 'http://127.0.0.1:5087/api/session' -TimeoutSec 10
    if ($session.setupAvailable) {
        Warn 'the web app is offering first-run setup, so it did NOT read the account store'
        $ok = $false
    }
    else { Good ("web app serving, and it read the accounts at {0}" -f $session.store) }
}
catch { Warn ("could not reach the web app: {0}" -f $_.Exception.Message); $ok = $false }

if ($fingerprintBefore) {
    $after = & $newExe cert 2>&1 | Out-String
    if ($after -match 'SHA-256\s+([0-9A-Fa-f:]{20,})') {
        if ($Matches[1] -eq $fingerprintBefore) { Good 'certificate fingerprint unchanged, so nobody has to re-trust it' }
        else { Warn 'THE CERTIFICATE FINGERPRINT CHANGED. Anyone who trusted the old one must re-trust.'; $ok = $false }
    }
}

Step 'Removing the old install'
if ($ok) {
    Note 'Only now, and only because everything above passed - it is the way back if anything had not.'
    Remove-Item -Path $OldInstall -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path $OldInstall) { Warn ("{0} could not be removed; delete it by hand once nothing holds it" -f $OldInstall) }
    else { Good ("{0} removed" -f $OldInstall) }
}
else { Warn ("LEFT IN PLACE at {0}, because a check above did not pass. Fix that first." -f $OldInstall) }

Write-Host ''
if ($ok) { Write-Host '  Migrated. This site is Open True View.' -ForegroundColor Green }
else { Write-Host '  Migrated with warnings - read them above before walking away.' -ForegroundColor Yellow }
Write-Host ''
