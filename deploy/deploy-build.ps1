<#
.SYNOPSIS
  Replace the installed Open True View with a staged build, and prove afterwards that it works.

.DESCRIPTION
  The install lives at C:\Program Files\OpenTrueView and is read-only to the account both
  processes run as, which is the point of it being there - so a deploy needs an elevated console.
  It also needs both processes stopped, because you cannot overwrite a running program, and that
  means the property is not being recorded for the length of this script. That is the whole
  reason this is one ordered script rather than a list of steps somebody types: typing them takes
  minutes and this takes seconds.

  The ordering is taken from migrate-to-opentrueview.ps1, which is the only deploy this site has
  ever done, and it is the same in every respect that matters:

    - everything checkable is checked BEFORE the recorder stops, so an install that cannot
      proceed never stops recording in order to find that out;
    - it copies a staged build that has already passed its own self-test, rather than publishing
      inside the elevated step - the one hard-to-undo step introduces no build nobody has run;
    - the recorder is stopped with a stop file and never killed, because an open clip can be ten
      minutes long and its sidecar is written when the clip closes;
    - the previous install is kept, so there is a way back;
    - and it verifies with the heartbeat's own fields rather than with "the copy succeeded".

  DRY RUN BY DEFAULT. Pass -Apply to act.

.PARAMETER Staging
  A directory holding an already-published Open True View - both projects, into one folder. This
  script runs its self-test before it stops anything, so a staged build that fails is a deploy
  that never happens rather than a site left on a broken one.

.PARAMETER Install
  Where it goes. The default is where this site's two scheduled tasks already point, and a
  scheduled task stores an absolute path - so changing this means re-pointing both entries with
  'autostart --install', run from the new location.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\deploy-build.ps1 -Staging C:\stage

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\deploy-build.ps1 -Staging C:\stage -Apply

.NOTES
  Needs an elevated console for three reasons and no others: C:\Program Files is not writable
  otherwise, neither scheduled task can be read from a standard token, and neither can be
  started. A task query refused for permission is NOT the same as a task that is not there -
  this project has misread that once already and reported a working boot entry as absent.
#>

[CmdletBinding()]
param(
    [switch] $Apply,
    [Parameter(Mandatory = $true)] [string] $Staging,
    [string] $Install = 'C:\Program Files\OpenTrueView',
    [string] $Data    = 'C:\ProgramData\OpenTrueView',
    [string] $WebUrl  = 'http://127.0.0.1:5087'
)

$ErrorActionPreference = 'Stop'

$Tasks    = @('OpenTrueView recorder', 'OpenTrueView web')
$Config   = Join-Path $Data 'opentrueview.json'
$Beat     = Join-Path $Data 'recorder.json'
$StopFile = Join-Path $Data 'recorder.stop'
$Previous = $Install + '.previous'

$script:steps = 0
function Step($text) { $script:steps++; Write-Host ''; Write-Host ("[{0}] {1}" -f $script:steps, $text) -ForegroundColor Cyan }
function Note($text) { Write-Host ("      {0}" -f $text) -ForegroundColor DarkGray }
function Good($text) { Write-Host ("      {0}" -f $text) -ForegroundColor Green }
function Warn($text) { Write-Host ("  !   {0}" -f $text) -ForegroundColor Yellow }
function Die($text)  { Write-Host ''; Write-Host ("ABORTED: {0}" -f $text) -ForegroundColor Red; exit 1 }

function Act($what, [scriptblock] $do) {
    if ($Apply) { Note $what; & $do }
    else { Write-Host ("      would: {0}" -f $what) -ForegroundColor DarkYellow }
}

Write-Host ''
Write-Host '  Open True View  ->  deploy a staged build' -ForegroundColor White
if (-not $Apply) { Write-Host '  DRY RUN - nothing is changed. Re-run with -Apply to act.' -ForegroundColor Yellow }

# =============================================================================================
# Preconditions. All of them before anything stops.
# =============================================================================================
Step 'Checking preconditions'

$identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$elevated  = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if ($elevated) { Good ("elevated, as {0}" -f $identity.Name) }
elseif ($Apply) {
    Die 'This needs an elevated console: C:\Program Files is not writable otherwise, and neither scheduled task can be read or started from a standard token.'
}
else {
    Warn ("not elevated, as {0} - this is a preview only, and -Apply would refuse" -f $identity.Name)
    Note 'Two checks below cannot answer from here and will say so rather than guess.'
}

# Test-Path THROWS rather than answering false when a path contains a character a path may not
# contain, so every "is it there" below would abort with a raw PowerShell stack trace instead of
# this script's own message. That is not hypothetical tidiness: the way somebody gets here is by
# pasting a documented command with `<staging>` still in it, which is exactly what happened on
# 2026-08-23. The abort was safe - nothing had been touched - but a script whose whole job is to
# be trusted around a running NVR should say what is wrong in its own voice rather than leaving
# somebody to read ItemExistsArgumentError at an elevated prompt.
function Test-PathGiven($path, $label) {
    if ([string]::IsNullOrWhiteSpace($path)) { Die ("no {0} was given" -f $label) }
    if ($path.IndexOfAny([IO.Path]::GetInvalidPathChars()) -ge 0) {
        Die ("the {0} is not a usable path: {1}`n         If that still contains <angle brackets>, it is a placeholder from the documentation - replace it with the real folder." -f $label, $path)
    }
    return (Test-Path $path)
}

if (-not (Test-PathGiven $Staging 'staging folder')) { Die ("the staged build is not at {0}" -f $Staging) }
if (-not (Test-PathGiven $Install 'install directory')) { Die ("there is no install at {0} - this script replaces one, it does not create one" -f $Install) }
if (-not (Test-PathGiven $Config 'config path'))  { Die ("no config at {0}. The install is deliberately empty of one, so this is the file both processes resolve." -f $Config) }
Good ("config is at {0}" -f $Config)

# A published web app whose wwwroot did not come with it starts, binds its port, and answers 404
# for every page. The app refuses to start without it - and that refusal must not be discovered
# at three in the morning by a site that is also not recording.
foreach ($needed in @('OpenTrueView.Probe.exe', 'OpenTrueView.Web.exe', 'wwwroot\login.html', 'wwwroot\settings.html')) {
    if (-not (Test-Path (Join-Path $Staging $needed))) {
        Die ("the staged build has no {0} - publish BOTH projects into {1} first" -f $needed, $Staging)
    }
}
Good 'staged build has both apphosts and its pages'

# An install directory must contain NO config. Config resolution is three ordered rules and a
# scheduled task cannot set an environment variable, so the only way an entry can pin the
# installed config is for rule 2 - "a config in the working directory" - to find nothing.
if (Test-Path (Join-Path $Staging 'opentrueview.json')) {
    Die 'the staged build contains an opentrueview.json. An installed copy must not: a task pins its config by having rule 2 fall through, and this would silently aim the recorder at that file instead.'
}
Good 'no config inside the staged build, so the installed path is what a task will resolve'

# ---------------------------------------------------------------------------------------------
# WHAT IS ACTUALLY CHANGING. Until 2026-08-23 this script could say a great deal about whether a
# deploy would work and nothing whatever about what was in it - so "what is not running" was a
# commit hash somebody re-derived by hand and wrote into CLAUDE.md, where that file records it
# being wrong three times and going stale once in the act of being written down. The answer was in
# the binaries the whole time: the SDK stamps the source commit into ProductVersion.
#
# READ OFF THE FILES, NOT OFF THE REPOSITORY. `git rev-parse HEAD` answers what the working tree
# is now, which is not necessarily what was published into the staging folder an hour ago - and it
# is the staged bits that are about to become the property's recorder. It also means the installed
# build can be asked about while it is running and owned by SYSTEM, because reading a file needs no
# privilege that a process query does.
# ---------------------------------------------------------------------------------------------
Step 'Reading what is being installed'

function Get-BuildStamp($path) {
    if (-not (Test-Path $path)) { return $null }
    try { $product = [Diagnostics.FileVersionInfo]::GetVersionInfo($path).ProductVersion }
    catch { return $null }
    if (-not $product) { return $null }

    $plus = $product.IndexOf('+')
    if ($plus -lt 0) { return [pscustomobject]@{ Commit = $null; Dirty = $false } }

    $meta  = $product.Substring($plus + 1).Trim()
    $dirty = $false
    if ($meta.EndsWith('.dirty')) { $dirty = $true; $meta = $meta.Substring(0, $meta.Length - 6) }

    # Anything that is not a hex sha is not something to report as one.
    if ($meta -notmatch '^[0-9a-fA-F]{7,40}$') { return [pscustomobject]@{ Commit = $null; Dirty = $dirty } }
    return [pscustomobject]@{ Commit = $meta.ToLowerInvariant(); Dirty = $dirty }
}

function Format-Stamp($stamp) {
    if ($null -eq $stamp)        { return 'not stamped (built without git history)' }
    if ($null -eq $stamp.Commit) {
        if ($stamp.Dirty) { return 'not stamped, and built over uncommitted changes' }
        return 'not stamped (built without git history)'
    }
    $short = $stamp.Commit.Substring(0, 7)
    if ($stamp.Dirty) { return ($short + ' plus uncommitted changes') }
    return $short
}

$stagedStamp    = Get-BuildStamp (Join-Path $Staging 'OpenTrueView.Probe.exe')
$installedStamp = Get-BuildStamp (Join-Path $Install 'OpenTrueView.Probe.exe')

Note ("installed   {0}" -f (Format-Stamp $installedStamp))
Note ("staged      {0}" -f (Format-Stamp $stagedStamp))

# The two apphosts are published together and must agree. They disagreeing means a staging folder
# assembled from two different builds, which is a partial deploy waiting to happen.
$stagedWeb = Get-BuildStamp (Join-Path $Staging 'OpenTrueView.Web.exe')
if ($stagedStamp -and $stagedWeb -and $stagedStamp.Commit -and $stagedWeb.Commit -and
    $stagedStamp.Commit -ne $stagedWeb.Commit) {
    Die ("the staged recorder and web app were built from different commits ({0} and {1}). Publish both projects into {2} from one tree." -f (Format-Stamp $stagedStamp), (Format-Stamp $stagedWeb), $Staging)
}

# A DIRTY BUILD IS WARNED ABOUT AND NOT REFUSED, and the line between those is whether the thing
# being prevented can be undone. Serving plain HTTP off loopback is refused because a password that
# has crossed the network cannot be un-crossed; splicing an export across a gap is refused because
# the file goes to somebody outside. This is neither: the cost of installing a build nobody can
# reproduce is that nothing afterwards can say what is running, and the remedy is to commit and
# deploy again. Refusing here would also block the one case where it is most likely to be
# deliberate, which is somebody fixing a property that is not recording.
if ($stagedStamp -and $stagedStamp.Dirty) {
    Warn 'the staged build was made over uncommitted changes, so its commit names what it was closest to rather than what it contains.'
    Note 'Nothing afterwards - not this script, not the heartbeat, not the machine panel - will be able to say what is running beyond that.'
    Note 'Commit first and re-publish if this is not deliberate.'
}
if ($stagedStamp -and -not $stagedStamp.Commit) {
    Warn 'the staged build carries no commit at all, so what is being installed cannot be identified afterwards.'
}

# Stopping the recorder costs the property seconds of not being recorded. Doing that to install the
# code that is already running is a cost with nothing on the other side of it, so it is said plainly
# and left as the operator's call - the same shape as the retention reset, which prints what it
# would delete rather than deciding.
if ($stagedStamp -and $installedStamp -and $stagedStamp.Commit -and $installedStamp.Commit -and
    -not $stagedStamp.Dirty -and -not $installedStamp.Dirty -and
    $stagedStamp.Commit -eq $installedStamp.Commit) {
    Warn ("the staged build is the same commit that is already installed ({0})." -f (Format-Stamp $stagedStamp))
    Note 'This would stop the recorder, and the property would not be recorded for those seconds, to install identical code.'
}

# WHAT IS GOING IN, WHERE THERE IS A REPOSITORY TO ASK. Best effort and never load-bearing: the
# script must work from a machine that has the staged bits and no source at all, which is what a
# real deployment looks like. Where it can answer, this is the count CLAUDE.md has been keeping by
# hand - and the reason it is worth printing here is that this is the moment somebody decides
# whether the deploy is worth the seconds.
if ($stagedStamp -and $installedStamp -and $stagedStamp.Commit -and $installedStamp.Commit -and
    $stagedStamp.Commit -ne $installedStamp.Commit) {

    $repo = Split-Path -Parent $PSScriptRoot
    if (Test-Path (Join-Path $repo '.git')) {
        $range = "{0}..{1}" -f $installedStamp.Commit, $stagedStamp.Commit
        $log = & git -C $repo log --oneline $range 2>$null
        if ($LASTEXITCODE -eq 0 -and $log) {
            Write-Host ''
            Note ("{0} commit(s) going in:" -f @($log).Count)
            foreach ($line in @($log)) { Note ("  " + $line) }
        }
        elseif ($LASTEXITCODE -ne 0) {
            Note 'this repository does not hold both commits, so what is going in cannot be listed here.'
        }
    }
}

# The rule the migration proved worth having: only ever copy bits that have passed the self-test.
# Run against a scratch config so nothing it does can touch this site's accounts, certificate or
# event log - the self-test wrote 120 fabricated entries into the live audit trail once.
Step 'Self-testing the staged build'
Note 'Because the elevated step should only ever install bits somebody has already run.'

$scratch = Join-Path ([IO.Path]::GetTempPath()) ("otv-deploy-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$savedConfigVar = $env:OPENTRUEVIEW_CONFIG
try {
    $env:OPENTRUEVIEW_CONFIG = Join-Path $scratch 'opentrueview.json'
    $selftest = & (Join-Path $Staging 'OpenTrueView.Probe.exe') selftest 2>&1
    $passed = ($selftest | Select-String -SimpleMatch 'All checks passed').Count -gt 0
    $failed = ($selftest | Select-String -SimpleMatch '[FAIL]').Count
}
finally {
    $env:OPENTRUEVIEW_CONFIG = $savedConfigVar
    Remove-Item -Path $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

if (-not $passed) {
    $failed | Out-Null
    Die ("the staged build does not pass its own self-test ({0} failing check(s)). Nothing has been stopped." -f $failed)
}
Good ("staged build passes its self-test ({0} checks)" -f ($selftest | Select-String -SimpleMatch '[PASS]').Count)

# FFmpeg is the one binary this product cannot work without, and the question is not whether this
# console can start it - it is whether the account that records can. Six cameras recorded nothing
# for six hours because those two answers differed.
Step 'Checking FFmpeg for the account that records'
Note 'Not whether this console can start it. "Can I" and "can the account that records" are'
Note 'different questions with different answers, and only the second one matters.'

$checkOutput = & (Join-Path $Staging 'OpenTrueView.Probe.exe') config check 2>&1 | ForEach-Object { $_.ToString() }
$at = ($checkOutput | Select-String -SimpleMatch 'FFmpeg:' | Select-Object -First 1)

if ($at) {
    # The verdict about a *service* is in the lines under the headline, not in it - the headline
    # names the copy this console would start, and on this host those are two different binaries.
    # The headline plus its own indented continuation lines and nothing else. Taking a fixed
    # number of lines swept in "Connecting to 14 camera(s)..." - the next thing config check
    # prints - and reported it under a heading about FFmpeg, which is a small version of exactly
    # the fault this step exists to avoid.
    $from = $at.LineNumber
    $block = @($at.Line)
    while ($from -lt $checkOutput.Count -and $checkOutput[$from] -match '^\s+\S' -and $checkOutput[$from] -notmatch 'Connecting to') {
        $block += $checkOutput[$from]
        $from++
    }

    foreach ($l in $block) {
        if ($l -match 'FFmpeg: FAIL') {
            Die ("FFmpeg could not be started at all: {0}. A recorder without it arms every camera and detects on none." -f $l.Trim())
        }
        if ($l -match 'a service cannot') {
            Die ("FFmpeg resolves for you and NOT for a service: {0}. Both processes run as SYSTEM, so this is the state that cost six cameras six hours. Put it on the machine PATH first." -f $l.Trim())
        }
    }

    foreach ($l in $block) { if ($l.Trim()) { Good $l.Trim() } }

    if (-not ($block | Where-Object { $_ -match 'so a service finds it too' })) {
        Warn 'nothing above says a service would find it - check by hand before -Apply'
    }
}
else { Warn 'could not read an FFmpeg verdict from config check - check it by hand before -Apply' }

Step 'Checking the two boot entries'
if ($elevated) {
    foreach ($t in $Tasks) {
        $q = schtasks /query /tn $t /fo LIST 2>&1
        if ($LASTEXITCODE -ne 0) { Die ("scheduled task '{0}' could not be read: {1}. It is what restarts this site; do not deploy without it." -f $t, ($q -join ' ')) }
        Good ("'{0}' is present" -f $t)
    }
}
else { Warn 'CANNOT TELL from here - a task created elevated cannot be queried by a standard token, and refused is not the same as absent' }

# =============================================================================================
# Keep the way back. A copy rather than a rename, because the tasks name the install path itself
# and it must exist at that exact path throughout.
# =============================================================================================
Step 'Keeping the previous install'
Note ("{0}" -f $Previous)
Note 'If anything below fails, robocopy this back over the install and schtasks /run both entries.'
Act ("copy {0} -> {1}" -f $Install, $Previous) {
    if (Test-Path $Previous) { Remove-Item -Path $Previous -Recurse -Force }
    robocopy $Install $Previous /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Die 'could not copy the previous install aside. Nothing has been stopped.' }
    $global:LASTEXITCODE = 0
}

# =============================================================================================
# From here the property is not being recorded. Everything below is measured.
# =============================================================================================
Step 'Stopping the recorder cleanly'
Note 'A kill is not acceptable: an open clip can be ten minutes long, and the sidecar that records'
Note 'where the trigger fell inside it is written when the clip closes. A hard stop during an'
Note 'earlier migration left seven clips with no index entry.'

$downFrom = Get-Date
if ($Apply) {
    if (Test-Path $Beat) {
        Set-Content -Path $StopFile -Value '' -Encoding utf8
        $waited = 0
        while ((Test-Path $Beat) -and $waited -lt 120) { Start-Sleep -Seconds 2; $waited += 2 }
        if (Test-Path $Beat) {
            Remove-Item -Path $StopFile -ErrorAction SilentlyContinue
            Die 'the recorder did not stop within two minutes. It is still running and nothing has been replaced. Do not kill it - find out why it is not closing its clips first.'
        }
        Good ("recorder stopped cleanly in about {0}s, closing and indexing any open clip" -f $waited)
    }
    else { Good 'no recorder heartbeat, so nothing was recording' }
}
else { Write-Host '      would: put down recorder.stop and wait for the heartbeat to go' -ForegroundColor DarkYellow }

Step 'Stopping the web app'
Note 'It holds no footage open, so ending the task is enough - but it does hold its own DLLs.'
Act 'end both scheduled tasks and stop anything left running' {
    foreach ($t in $Tasks) { schtasks /end /tn $t 2>&1 | Out-Null }
    $global:LASTEXITCODE = 0
    Get-Process -Name 'OpenTrueView.Web', 'OpenTrueView.Probe' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}

# =============================================================================================
Step 'Installing the staged build'
Note 'Mirrored rather than merged, so a file from an older build cannot survive into this one.'
Note 'The previous install is beside it, which is what makes that safe.'
Act ("{0}  ->  {1}" -f $Staging, $Install) {
    robocopy $Staging $Install /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) {
        Die ("the copy failed. The previous install is at {0} - robocopy it back over {1} and schtasks /run both entries." -f $Previous, $Install)
    }
    $global:LASTEXITCODE = 0
}

Step 'Starting both again'
Note 'Through the scheduled tasks, not from this console: a recorder started from a terminal dies'
Note 'with it, cleanly, which reads exactly like somebody stopping it on purpose.'
Act 'schtasks /run for the recorder and the web app' {
    schtasks /run /tn 'OpenTrueView recorder' 2>&1 | Out-Null
    schtasks /run /tn 'OpenTrueView web' 2>&1 | Out-Null
    $global:LASTEXITCODE = 0
}

# =============================================================================================
# Verify by looking, not by reading back what we just did.
# =============================================================================================
Step 'Verifying'

if (-not $Apply) {
    Write-Host '      would: wait for the heartbeat, then check LiveTunables, the cameras and the pages' -ForegroundColor DarkYellow
    Write-Host ''
    Write-Host '  Dry run complete. Nothing was changed.' -ForegroundColor Yellow
    exit 0
}

$ok = $true

$waited = 0
while ((-not (Test-Path $Beat)) -and $waited -lt 90) { Start-Sleep -Seconds 2; $waited += 2 }

if (Test-Path $Beat) {
    $downFor = [int]((Get-Date) - $downFrom).TotalSeconds
    Good ("heartbeat back after about {0}s - the property was not recorded for that long" -f $downFor)

    $beat = Get-Content $Beat -Raw | ConvertFrom-Json
    $armed = @($beat.Cameras).Count
    $detecting = @($beat.Cameras | Where-Object { $_.Detecting -eq $true }).Count

    # The point of this particular deploy. An older recorder has no such field, answers a live
    # setting with "it is an older build that cannot be told about this one", and is right to.
    if ($beat.LiveTunables -eq $true) { Good 'LiveTunables: true - live settings are in force on this recorder' }
    else { Warn 'LiveTunables is absent or false - this recorder still needs a restart for every setting'; $ok = $false }

    Good ("recorder pid {0}, {1} camera(s) armed, {2} detecting" -f $beat.Pid, $armed, $detecting)
    if ($detecting -lt $armed) {
        Warn ("{0} camera(s) are armed and NOT detecting - check FFmpeg for the recorder's account" -f ($armed - $detecting))
        $ok = $false
    }

    # THE ONE CHECK THAT ASKS WHETHER THIS DEPLOY HAPPENED AT ALL. Everything above says the
    # recorder is healthy, and a recorder that came back on the OLD build is perfectly healthy -
    # it is simply not the thing that was just installed. Copying files and restarting are two
    # steps, and until the recorder could state its own commit there was no way to tell the
    # difference from out here: same pid behaviour, same camera counts, same green light.
    #
    # It is compared against the STAGED stamp rather than the installed one, deliberately. Both
    # should be identical by now, and if the copy silently did not land, comparing the recorder
    # against the install would compare two copies of the old build and agree.
    if ($null -eq $beat.Build) {
        Warn 'the recorder does not report which build it is, so it predates that field - it is not the build just installed.'
        Note 'Expected once, on the deploy that first installs this. If it says this again next time, the restart is not taking.'
    }
    elseif ($stagedStamp -and $stagedStamp.Commit) {
        if ($beat.Build.Commit -eq $stagedStamp.Commit -and $beat.Build.Dirty -eq $stagedStamp.Dirty) {
            Good ("the running recorder is the build just installed ({0})" -f (Format-Stamp $stagedStamp))
        }
        else {
            $running = [pscustomobject]@{ Commit = $beat.Build.Commit; Dirty = $beat.Build.Dirty }
            Warn ("the recorder is running {0}, not the {1} just installed - the restart did not take" -f (Format-Stamp $running), (Format-Stamp $stagedStamp))
            $ok = $false
        }
    }
}
else { Warn 'no heartbeat - the recorder did not start'; $ok = $false }

try {
    $session = Invoke-RestMethod -Uri ($WebUrl + '/api/session') -TimeoutSec 15
    if ($session.setupAvailable -eq $true) {
        Warn 'the web app offers to create a first administrator - it did not read the account store'
        $ok = $false
    }
    else { Good 'web app is serving, and read the accounts rather than concluding there are none' }
}
catch { Warn ("the web app did not answer on {0}: {1}" -f $WebUrl, $_.Exception.Message); $ok = $false }

# Nothing here touches the certificate, so its fingerprint must be exactly what it was. Printed
# rather than compared, because the only honest comparison is against what somebody wrote down.
$fingerprint = & (Join-Path $Install 'OpenTrueView.Probe.exe') cert 2>&1 | Select-String -SimpleMatch 'SHA-256'
if ($fingerprint) { Note (($fingerprint | Select-Object -First 1).ToString().Trim()) }

Write-Host ''
if ($ok) {
    Write-Host '  Deployed, and verified by the heartbeat rather than by the copy.' -ForegroundColor Green
    Write-Host ("  The previous install is kept at {0} - delete it when you are satisfied." -f $Previous) -ForegroundColor DarkGray
}
else {
    Write-Host '  Deployed, but something above is not right.' -ForegroundColor Yellow
    Write-Host ("  To go back: robocopy `"{0}`" `"{1}`" /MIR, then schtasks /run both entries." -f $Previous, $Install) -ForegroundColor Yellow
    exit 1
}
