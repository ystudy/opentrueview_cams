<#
.SYNOPSIS
  Take Open True View off this machine, and keep the footage unless somebody says otherwise.

.DESCRIPTION
  The ordering is the easy part and it is already established by migrate-to-opentrueview.ps1:

    1. remove the boot entries FIRST, so nothing restarts onto paths that are about to vanish;
    2. stop the recorder with a STOP FILE and never a kill - an open clip can be ten minutes
       long, and the sidecar recording where the trigger fell inside it is written when the clip
       closes. A hard stop during an earlier migration left seven clips with no index entry;
    3. then remove.

  THE DIFFICULT PART IS THE FOOTAGE, and it is a real difficulty rather than a formality. This
  site holds hundreds of gigabytes of real evidence of a real property, some of it under legal
  hold. So:

    - Keeping it is the default and deleting it is a separate explicit flag. Removing software
      must not remove evidence as a side effect - the same rule 'config remove' already follows,
      where removing a camera keeps its footage and the confirmation says so.
    - A delete REFUSES while anything is on legal hold, and names it. A hold is a promise made
      to somebody outside this system, and it is exactly the footage most likely to matter.
    - The event log is not binned quietly. It is the record of who did what to this site, and an
      uninstaller that erases the audit trail is a convenience for precisely the wrong person.
      It is copied out first and this says where it went.

  TWO THINGS IT DELIBERATELY LEAVES ALONE:

    - The FFmpeg entry on the machine PATH. This cannot know whether it put it there, and other
      things on this host may depend on it. Removing a PATH entry somebody else relies on is a
      worse outcome than leaving a directory behind.
    - C:\CamWatch-AI, or wherever the object detector lives. That is outside the product by
      design - Open True View ships no model and no inference runtime, which is the whole point -
      so it is not this script's to remove.

  DRY RUN BY DEFAULT. Pass -Apply to act.

.PARAMETER DeleteFootage
  Also delete the footage root. Refused while anything is on legal hold. Without this the video
  stays exactly where it is and this says how much of it there is.

.PARAMETER KeepData
  Leave C:\ProgramData\OpenTrueView alone - the config, the accounts, the certificate and the
  event log. Useful when this is a move rather than a removal.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\uninstall.ps1

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\uninstall.ps1 -Apply

.NOTES
  Needs an elevated console: C:\Program Files is not writable otherwise, and neither scheduled
  task can be read or deleted from a standard token. A task query refused for permission is NOT
  the same as a task that is not there, so a refused query here is reported as unknown and the
  delete is attempted anyway - deleting may well work where querying did not.
#>

[CmdletBinding()]
param(
    [switch] $Apply,
    [switch] $DeleteFootage,
    [switch] $KeepData,
    [string] $Install = 'C:\Program Files\OpenTrueView'
)

$ErrorActionPreference = 'Stop'

# Derived and never a parameter, for the reason install.ps1 sets out at length: rule three of
# config resolution is compiled into the product, so a parameter here would only change where
# this script looked while every command still read the real one.
$Data = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'OpenTrueView'

$Tasks    = @('OpenTrueView recorder', 'OpenTrueView web')
$Config   = Join-Path $Data 'opentrueview.json'
$Beat     = Join-Path $Data 'recorder.json'
$StopFile = Join-Path $Data 'recorder.stop'
$Events   = Join-Path $Data 'events.jsonl'
$Probe    = Join-Path $Install 'OpenTrueView.Probe.exe'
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
Write-Host '  Open True View  ->  remove it from this machine' -ForegroundColor White
if (-not $Apply) { Write-Host '  DRY RUN - nothing is removed. Re-run with -Apply to act.' -ForegroundColor Yellow }

# =============================================================================================
Step 'Checking preconditions'

$identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$elevated  = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if ($elevated) { Good ("elevated, as {0}" -f $identity.Name) }
elseif ($Apply) { Die 'This needs an elevated console: C:\Program Files is not writable otherwise, and neither scheduled task can be removed.' }
else { Warn ("not elevated, as {0} - this is a preview only, and -Apply would refuse" -f $identity.Name) }

if (-not (Test-Path $Install) -and -not (Test-Path $Data)) {
    Die ("there is nothing at {0} or {1}. Nothing to remove." -f $Install, $Data)
}

<#
  Both of these are the first two rules of config resolution, and on this script they are worse
  than they look. The footage root is read from $Data's config; the legal holds are read by
  running the installed build, which resolves the config the ordinary way. Point either of the
  first two rules somewhere else and those become TWO DIFFERENT SITES - so -DeleteFootage would
  check one site for holds and delete the other site's video.

  Not hypothetical. Exercising the hold refusal with OPENTRUEVIEW_CONFIG set to a scratch site did
  exactly that: it reported 283.8 GB at V:\OpenTrueView and asked the scratch site whether
  anything was held. It refused, because the scratch site had a hold - but it would equally have
  proceeded on a scratch site that had none.
#>
if ($env:OPENTRUEVIEW_CONFIG) {
    Die ("OPENTRUEVIEW_CONFIG is set to {0}. Clear it: the footage root is read from {1} while the legal holds would be read from that one, and those are two different sites." -f $env:OPENTRUEVIEW_CONFIG, $Config)
}

if (Test-Path (Join-Path (Get-Location) 'opentrueview.json')) {
    Die ("there is an opentrueview.json in the current directory ({0}). Rule two of config resolution would have the hold check answer about that site while this deleted the footage belonging to {1}. Run this from somewhere else." -f (Get-Location), $Config)
}
Good 'nothing is aiming this elsewhere, so the holds and the footage belong to the same site'

# What is actually here, said before anything is touched. The footage figure is the one somebody
# needs in front of them before choosing -DeleteFootage, and it is the one this script cannot
# put back afterwards.
$footageRoot = $null
if (Test-Path $Config) {
    try {
        $footageRoot = (Get-Content $Config -Raw | ConvertFrom-Json).storage.root
        Good ("config says the footage is at {0}" -f $footageRoot)
    }
    catch { Warn ("the config at {0} could not be read, so the footage root is unknown" -f $Config) }
}
else { Warn 'no config, so this cannot say where the footage is' }

if ($footageRoot -and (Test-Path $footageRoot)) {
    $bytes = (Get-ChildItem $footageRoot -Recurse -File -ErrorAction SilentlyContinue |
              Measure-Object -Property Length -Sum).Sum
    Note ("{0:N1} GB of footage on disk, decimal - Explorer will call it {1:N1} GB" -f ($bytes / 1e9), ($bytes / 1GB))
}

# =============================================================================================
# The refusal. Before anything is removed, because a hold is a promise to somebody outside this
# system and the whole point of it is that a policy cannot quietly override it.
# =============================================================================================
if ($DeleteFootage) {
    Step 'Checking for legal holds'
    Note 'A hold is a promise made to somebody outside this system. Deleting held footage as a'
    Note 'side effect of removing software is the one thing this must not be able to do.'

    if (Test-Path $Probe) {
        $held = & $Probe hold --list 2>&1 | ForEach-Object { $_.ToString() }

        if ($held -match 'Nothing is on legal hold') { Good 'nothing is on legal hold' }
        else {
            Write-Host ''
            $held | ForEach-Object { Write-Host ("      {0}" -f $_) -ForegroundColor Yellow }
            Die 'footage is on legal hold. Release each hold deliberately first, or re-run without -DeleteFootage and keep the video.'
        }
    }
    else {
        Die ("-DeleteFootage needs {0} to ask about legal holds, and it is not there. Re-run without it and delete the footage by hand once you have checked." -f $Probe)
    }
}
else {
    Step 'The footage is being kept'
    Note 'That is the default and it is deliberate: removing software must not remove evidence.'
    if ($footageRoot) { Note ("{0} will be left exactly as it is." -f $footageRoot) }
    Note 'Re-run with -DeleteFootage to remove it too, which is refused while anything is held.'
}

# =============================================================================================
# Remove the entries FIRST, so nothing restarts onto what is about to go.
# =============================================================================================
Step 'Removing the start-up entries'
Note 'First, so nothing can restart onto paths that are about to stop existing.'

foreach ($t in $Tasks) {
    if ($elevated) {
        $q = schtasks /query /tn $t 2>&1
        $there = $LASTEXITCODE -eq 0
        $global:LASTEXITCODE = 0

        if ($there) { Note ("'{0}' is present" -f $t) }
        else {
            # Denied is not absent. Reading the one as the other reported a working boot entry as
            # missing once already, and here it would mean quietly leaving one behind.
            if ($q -match 'Access is denied') { Warn ("'{0}' could not be read from here - the delete is attempted anyway" -f $t) }
            else { Note ("'{0}' is not there" -f $t) }
        }
    }
    else { Warn ("CANNOT TELL whether '{0}' exists - a task created elevated cannot be queried by a standard token" -f $t) }

    Act ("delete scheduled task '{0}'" -f $t) {
        schtasks /delete /tn $t /f 2>&1 | Out-Null
        $global:LASTEXITCODE = 0
    }
}

# =============================================================================================
Step 'Stopping the recorder cleanly'
Note 'A stop file, never a kill: an open clip can be ten minutes long and its sidecar - which'
Note 'records where the trigger fell inside it - is written when the clip closes.'

if ($Apply) {
    if (Test-Path $Beat) {
        Set-Content -Path $StopFile -Value '' -Encoding utf8
        $waited = 0
        while ((Test-Path $Beat) -and $waited -lt 120) { Start-Sleep -Seconds 2; $waited += 2 }

        if (Test-Path $Beat) {
            Remove-Item -Path $StopFile -ErrorAction SilentlyContinue
            Die 'the recorder did not stop within two minutes. Nothing has been removed beyond the start-up entries. Do not kill it - find out why it is not closing its clips first.'
        }
        Good ("recorder stopped cleanly in about {0}s, closing and indexing any open clip" -f $waited)
    }
    else { Good 'no recorder heartbeat, so nothing was recording' }
}
else { Write-Host '      would: put down recorder.stop and wait for the heartbeat to go' -ForegroundColor DarkYellow }

Step 'Stopping the web app'
Act 'end both tasks and stop anything left running' {
    foreach ($t in $Tasks) { schtasks /end /tn $t 2>&1 | Out-Null }
    $global:LASTEXITCODE = 0
    Get-Process -Name 'OpenTrueView.Web', 'OpenTrueView.Probe' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}

# =============================================================================================
# The audit trail leaves before the directory that holds it does.
# =============================================================================================
if ((Test-Path $Events) -and -not $KeepData) {
    Step 'Keeping the audit trail'
    Note 'It is the record of who did what to this site - who signed in, who released a hold,'
    Note 'who took an export off the property. An uninstaller that erases that is a convenience'
    Note 'for exactly the wrong person.'

    $kept = Join-Path ([Environment]::GetFolderPath('Desktop')) ("opentrueview-events-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + ".jsonl")
    Act ("copy {0} -> {1}" -f $Events, $kept) { Copy-Item $Events $kept -Force }
    Note ("It will be at {0}" -f $kept)
}

# =============================================================================================
Step 'Removing the install'
Act ("delete {0}" -f $Install) { if (Test-Path $Install) { Remove-Item $Install -Recurse -Force } }

if (Test-Path $Previous) {
    Act ("delete {0} - the way back from the last deploy" -f $Previous) { Remove-Item $Previous -Recurse -Force }
}

if ($KeepData) {
    Step 'Keeping the data directory'
    Note ("{0} is untouched: the config, the accounts, the certificate and the event log." -f $Data)
}
else {
    Step 'Removing the data directory'
    Note 'The config, the accounts, the certificate, the event log, the clock history and the'
    Note 'decode verdict. The certificate goes with it, so anything that trusted its fingerprint'
    Note 'will have to trust a new one if this is ever reinstalled.'
    Act ("delete {0}" -f $Data) { if (Test-Path $Data) { Remove-Item $Data -Recurse -Force } }
}

if ($DeleteFootage -and $footageRoot) {
    Step 'Removing the footage'
    Warn 'This is the step that does not come back.'
    Act ("delete {0}" -f $footageRoot) { if (Test-Path $footageRoot) { Remove-Item $footageRoot -Recurse -Force } }
}

# =============================================================================================
Write-Host ''

if (-not $Apply) {
    Write-Host '  Dry run complete. Nothing was removed.' -ForegroundColor Yellow
    Write-Host ''
    exit 0
}

Write-Host '  Removed.' -ForegroundColor Green
Write-Host ''
Write-Host '  Deliberately left alone:' -ForegroundColor White
Write-Host '    the FFmpeg entry on the machine PATH - this cannot know whether it put it there,' -ForegroundColor Gray
Write-Host '      and other things on this host may depend on it.' -ForegroundColor DarkGray
Write-Host '    the object detector, wherever it lives - it is outside the product by design.' -ForegroundColor Gray
if (-not $DeleteFootage -and $footageRoot) {
    Write-Host ("    the footage at {0} - delete it deliberately, or leave it." -f $footageRoot) -ForegroundColor Gray
}
Write-Host ''
