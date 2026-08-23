<#
.SYNOPSIS
  Install Open True View onto a machine that does not have it, and prove afterwards that what
  was installed can actually record.

.DESCRIPTION
  Until this existed a first install was somebody following prose. The pieces were all here -
  deploy-build.ps1 replaces an install and refuses outright if there is not one already,
  'autostart --install' does the two boot entries, 'autostart --grant-system' does two ACLs,
  'config init' does the file - and the ordering between them was in a document.

  Every step of that prose has cost this site something at least once:

    publish BOTH projects into one folder   a web app whose wwwroot did not come with it binds
                                            its port and answers 404 for every page
    no config inside the install            config resolution is three ordered rules and a task
                                            cannot set an environment variable, so the only way
                                            an entry can pin the installed config is for rule 2
                                            to find nothing beside the executable
    the camera password scope               dpapi-user cannot be read by SYSTEM, so a boot entry
                                            gives fourteen skips, "Nothing left to record", exit
                                            1, no heartbeat and a grey light - an install
                                            indistinguishable from no install
    autostart, run FROM the install         a task stores an absolute path; an earlier move left
                                            one naming a directory that no longer existed, and
                                            Task Scheduler called it healthy
    FFmpeg on the MACHINE path              six cameras recorded nothing for six hours because
                                            the account that records could not start it
    a footage root off C:                   validated by writing a file, because inspecting
                                            permissions proves nothing

  So this script is that ordering, run rather than read, with everything checkable checked
  before anything is created.

  THREE THINGS IT DELIBERATELY WILL NOT DO. They are what stops an installer becoming a
  liability, and each of them is somebody's decision rather than a default:

    - It will not choose the camera password scope or the boot variant. 'autostart --install'
      refuses rather than guessing, and this inherits that refusal instead of papering over it.
      -Autostart is 'none' unless somebody says otherwise.
    - It will not create the first administrator. That account is the site's, and the first-run
      form is loopback-only by construction.
    - It will not report success. It verifies with 'config check' from the installed build and
      prints what it found, because "the copy succeeded" is not evidence that anything records.

  DRY RUN BY DEFAULT. Pass -Apply to act.

.PARAMETER Staging
  A directory holding an already-published Open True View - BOTH projects, into one folder. It
  is self-tested here before anything is created, so a staged build that fails its own checks
  is an install that never happens rather than a machine left on a broken one.

.PARAMETER Footage
  Where the video goes. Required on a first install and ignored when a config already exists,
  because moving an existing site's footage root is a decision with consequences that belong to
  'config set storage.root' rather than to an installer. It must not be on the system drive.

.PARAMETER Autostart
  none (default), logon, or boot. Anything but 'none' runs 'autostart --install' from the
  install directory afterwards - and lets it refuse, which on a site whose cameras are not
  configured yet it will.

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\install.ps1 -Staging C:\stage -Footage V:\OpenTrueView

.EXAMPLE
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\deploy\install.ps1 -Staging C:\stage -Footage V:\OpenTrueView -Apply

.NOTES
  A default install needs an elevated console, for two specific reasons rather than as a blanket
  rule: C:\Program Files is not writable otherwise, and a scheduled task cannot be created from a
  standard token. Whether the first applies is decided by ATTEMPTING to write there rather than by
  reading an ACL - the same rule StorageTarget follows for a footage root - so an install into a
  directory this account owns, with -Autostart none, needs no elevation and says so. That is also
  what makes this script something somebody can exercise before they trust it with a property.

  To take it off again: uninstall.ps1, beside this file.
#>

[CmdletBinding()]
param(
    [switch] $Apply,
    [Parameter(Mandatory = $true)] [string] $Staging,
    [string] $Footage,
    [ValidateSet('none', 'logon', 'boot')] [string] $Autostart = 'none',
    [string] $Install = 'C:\Program Files\OpenTrueView'
)

$ErrorActionPreference = 'Stop'

<#
  Where the config, the accounts, the certificate and the event log live. DERIVED, never a
  parameter, and the difference is not style.

  Config resolution is three ordered rules: OPENTRUEVIEW_CONFIG, then a config in the working
  directory, then this. The third is compiled into the product, and it is what a scheduled task
  relies on - a task cannot set an environment variable, so the ONLY way an entry can pin its
  config is for the first two to find nothing. Nothing here can move it.

  This was a -Data parameter for one afternoon, and running the script is what showed why it
  must not be. Pointed at a scratch directory on a machine that already had a real site, it
  computed "there is no config here, so this is a first install", ran config init and config set
  - and every one of those commands resolved rule 3 and configured the LIVE site, pointing a
  recording property's footage root at a temp directory. It said it was creating a config at the
  scratch path throughout.

  A parameter for something the product does not actually let you choose is a parameter that
  silently does something else. It is the same fault the precondition below warns about - a
  config resolving somewhere other than where somebody thinks - arriving through this script
  rather than through the product.
#>
$Data = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'OpenTrueView'

$Config = Join-Path $Data 'opentrueview.json'
$Beat   = Join-Path $Data 'recorder.json'
$Probe  = Join-Path $Install 'OpenTrueView.Probe.exe'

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

<#
  Can this account create the install directory - decided by doing it, never by reading an ACL.

  The same rule StorageTarget follows when it validates a footage root by writing a file: share
  permissions, NTFS permissions and inherited deny rules layer in ways that make inspecting them
  prove nothing, and the one that gets it wrong prints the reassuring answer. Anything it creates
  in order to find out, it removes again - a dry run that leaves a directory behind is a dry run
  that changed something.
#>
function CanCreate($path) {
    $made = @()
    $walk = $path

    while ($walk -and -not (Test-Path $walk)) { $made = @($walk) + $made; $walk = Split-Path -Parent $walk }

    try {
        if (-not (Test-Path $path)) { New-Item -ItemType Directory -Path $path -Force -ErrorAction Stop | Out-Null }

        $witness = Join-Path $path ('.otv-write-' + [Guid]::NewGuid().ToString('N'))
        Set-Content -Path $witness -Value '' -ErrorAction Stop
        Remove-Item $witness -Force -ErrorAction SilentlyContinue
        return $true
    }
    catch { return $false }
    finally { foreach ($d in $made) { Remove-Item $d -Force -Recurse -ErrorAction SilentlyContinue } }
}

Write-Host ''
Write-Host '  Open True View  ->  first install' -ForegroundColor White
if (-not $Apply) { Write-Host '  DRY RUN - nothing is created. Re-run with -Apply to act.' -ForegroundColor Yellow }

# =============================================================================================
# Preconditions. All of them before anything is created, so a machine that cannot be installed
# onto never gets half of one.
# =============================================================================================
Step 'Checking preconditions'

$identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$elevated  = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

# Elevation is not one blanket requirement, it is two specific ones - and saying so is what makes
# this script something somebody can run before they believe it. A default install needs it,
# because C:\Program Files is not writable otherwise and a scheduled task cannot be created from a
# standard token. An install somewhere this account owns, with -Autostart none, needs neither.
if ($elevated) { Good ("elevated, as {0}" -f $identity.Name) }
else {
    Note ("not elevated, as {0} - checking whether that actually matters here" -f $identity.Name)

    if (-not (CanCreate $Install)) {
        Die ("{0} cannot be created or written as {1}. Re-run from an elevated console - that is what C:\Program Files being read-only to the recording account buys, and it is the point of installing there." -f $Install, $identity.Name)
    }
    Good ("{0} is writable as this account, tested by writing to it rather than by reading an ACL" -f $Install)

    if ($Autostart -ne 'none') {
        Die ("-Autostart {0} creates a scheduled task, which needs an elevated console. Re-run elevated, or install with -Autostart none and arm it afterwards." -f $Autostart)
    }
}

if (-not (Test-Path $Staging)) { Die ("the staged build is not at {0}" -f $Staging) }

# A published web app whose wwwroot did not come with it starts, binds its port, logs one
# warning, and answers 404 for every page in the site - a running server with no site.
foreach ($needed in @('OpenTrueView.Probe.exe', 'OpenTrueView.Web.exe', 'wwwroot\login.html', 'wwwroot\settings.html')) {
    if (-not (Test-Path (Join-Path $Staging $needed))) {
        Die ("the staged build has no {0} - publish BOTH projects into {1} first" -f $needed, $Staging)
    }
}
Good 'staged build has both apphosts and its pages'

# Config resolution is three ordered rules and a scheduled task cannot set an environment
# variable, so the ONLY way an entry can pin the installed config is for rule 2 - "a config in
# the working directory" - to find nothing beside the executable. A stray one here would
# silently aim the recorder at it, for ever, with nothing looking wrong.
if (Test-Path (Join-Path $Staging 'opentrueview.json')) {
    Die 'the staged build contains an opentrueview.json. An installed copy must not: a task pins its config by having rule 2 fall through, and this would silently aim the recorder at that file instead.'
}
Good 'no config inside the staged build, so the installed path is what a task will resolve'

# This process must not be pointed somewhere else either, or every command below - config init,
# config check, autostart - answers about a different site than the one being installed.
if ($env:OPENTRUEVIEW_CONFIG) {
    Die ("OPENTRUEVIEW_CONFIG is set to {0}. Clear it: every command below would configure that site rather than this machine's." -f $env:OPENTRUEVIEW_CONFIG)
}

# Rule two, and it applies to this script exactly as it applies to a scheduled task: a config in
# the WORKING DIRECTORY wins over the installed path, and the working directory here is wherever
# somebody happened to be standing when they ran this. A stray copy in a source tree would aim
# every config command below at it while this reported the installed path.
if (Test-Path (Join-Path (Get-Location) 'opentrueview.json')) {
    Die ("there is an opentrueview.json in the current directory ({0}). Rule two of config resolution would make every command below configure that site. Run this from somewhere else." -f (Get-Location))
}
Good 'nothing is aiming this elsewhere, so the installed path is what every command below resolves'

# This script creates; deploy-build.ps1 replaces. The difference is not tidiness - replacing
# means stopping a recorder cleanly, keeping the previous install and having a way back, and
# none of that machinery is here.
if (Test-Path $Beat) {
    Die 'a recorder is running here, so this machine already has a site. Use deploy-build.ps1, which stops it cleanly, keeps the previous install and can put it back.'
}

if (Test-Path $Probe) {
    Warn ("there is already an install at {0} and nothing is running from it" -f $Install)
    Note 'Treating this as finishing an install rather than starting one: the build is mirrored'
    Note 'in, and an existing config is left exactly as it is.'
}
else { Good ("nothing installed at {0} yet" -f $Install) }

$freshConfig = -not (Test-Path $Config)

if ($freshConfig) {
    if (-not $Footage) {
        Die "this machine has no config yet, so -Footage is required. 'config init' seeds C:\OpenTrueView\clips, and footage does not belong on the system drive - that is a decision rather than a default, which is why this asks rather than choosing."
    }

    $footageRoot = [IO.Path]::GetPathRoot([IO.Path]::GetFullPath($Footage))
    $systemRoot  = [IO.Path]::GetPathRoot($env:SystemDrive + '\')

    if ($footageRoot -eq $systemRoot) {
        Warn ("{0} is on the system drive. Several megabytes a second of video will fill it, and when it fills, this machine stops rather than this product." -f $Footage)
    }
    else { Good ("footage will go to {0}" -f $Footage) }
}
else {
    Good ("a config already exists at {0} - it will not be touched" -f $Config)
    if ($Footage) { Warn '-Footage is ignored when a config already exists. Move an existing root with: config set storage.root <path>' }
}

# The rule the migration and every deploy since have followed: only ever install bits that have
# passed their own self-test. Against a scratch config, so nothing it does can touch a real
# site's accounts, certificate or event log - the self-test wrote 120 fabricated entries into
# this site's live audit trail once.
Step 'Self-testing the staged build'
Note 'Because the elevated step should only ever install bits somebody has already run.'

$stagedProbe = Join-Path $Staging 'OpenTrueView.Probe.exe'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ("otv-install-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    $env:OPENTRUEVIEW_CONFIG = Join-Path $scratch 'opentrueview.json'

    $selftest = & $stagedProbe selftest 2>&1
    $passed = ($selftest | Select-String -SimpleMatch 'All checks passed').Count -gt 0
    $failed = ($selftest | Select-String -SimpleMatch '[FAIL]').Count

    # The FFmpeg verdict comes out of the same scratch site, and that is deliberate rather than
    # a shortcut. 'config check' refuses without a config - which on a machine being installed
    # for the first time is every machine - so asking it against this host's real config would
    # work on a site that already has one and silently answer nothing on the one case that
    # matters. What it reports about FFmpeg is a fact about the machine and the account, not
    # about the fleet, so a config with no cameras in it gives exactly the same answer in a
    # fraction of the time and touches nothing.
    & $stagedProbe config init | Out-Null
    $ffmpegReport = & $stagedProbe config check 2>&1 | ForEach-Object { $_.ToString() }
}
finally {
    # Back to nothing rather than to whatever it was: the precondition above already refused if
    # it had a value, so nothing is what it was.
    Remove-Item Env:\OPENTRUEVIEW_CONFIG -ErrorAction SilentlyContinue
    Remove-Item -Path $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

if (-not $passed) { Die ("the staged build does not pass its own self-test ({0} failing check(s)). Nothing has been created." -f $failed) }
Good ("staged build passes its self-test ({0} checks)" -f ($selftest | Select-String -SimpleMatch '[PASS]').Count)

# FFmpeg is the one binary this product cannot work without, and the question is not whether
# this console can start it - it is whether the account that records can. Six cameras recorded
# nothing for six hours because those two answers differed and nothing asked the second one.
Step 'Checking FFmpeg for the account that will record'
Note 'Not whether this console can start it. Those are different questions with different'
Note 'answers, and only the second one matters once this runs as a service.'

$at = ($ffmpegReport | Select-String -SimpleMatch 'FFmpeg:' | Select-Object -First 1)

if ($at) {
    $from = $at.LineNumber
    $block = @($at.Line)
    while ($from -lt $ffmpegReport.Count -and $ffmpegReport[$from] -match '^\s+\S' -and $ffmpegReport[$from] -notmatch 'Connecting to') {
        $block += $ffmpegReport[$from]
        $from++
    }

    foreach ($l in $block) {
        if ($l -match 'FFmpeg: FAIL') {
            Die ("FFmpeg cannot be started at all: {0}. A recorder without it arms every camera and detects on none." -f $l.Trim())
        }
        if ($l -match 'a service cannot') {
            Write-Host ''
            Write-Host '  FFmpeg resolves for you and NOT for a service. Both installed processes run as' -ForegroundColor Red
            Write-Host '  SYSTEM, which gets no user PATH, so this is the state that cost six cameras six' -ForegroundColor Red
            Write-Host '  hours. Put it somewhere every account can reach and add THAT to the machine PATH:' -ForegroundColor Red
            Write-Host ''
            Write-Host '      robocopy "<wherever it is>\bin" "C:\Program Files\FFmpeg\bin" /E' -ForegroundColor Yellow
            Write-Host ''
            Write-Host "      `$k = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment'" -ForegroundColor Yellow
            Write-Host "      `$raw = (Get-Item `$k).GetValue('Path', `$null, 'DoNotExpandEnvironmentNames')" -ForegroundColor Yellow
            Write-Host "      Set-ItemProperty `$k Path `"`$raw;C:\Program Files\FFmpeg\bin`" -Type ExpandString" -ForegroundColor Yellow
            Write-Host ''
            Write-Host '  Write the registry value directly and preserve its type. NEVER setx /M PATH "%PATH%;...":' -ForegroundColor DarkGray
            Write-Host '  %PATH% in an elevated cmd expands to the MERGED machine+user value, so it copies the' -ForegroundColor DarkGray
            Write-Host '  user PATH permanently into the machine one - the exact coupling this removes - writes' -ForegroundColor DarkGray
            Write-Host '  the result expanded, flattening every %SystemRoot%, and truncates at 1024 characters.' -ForegroundColor DarkGray
            Die 'FFmpeg is not reachable by the account that will record.'
        }
    }

    foreach ($l in $block) { if ($l.Trim()) { Good $l.Trim() } }

    if (-not ($block | Where-Object { $_ -match 'so a service finds it too' })) {
        Warn 'nothing above says a service would find it - check by hand before -Apply'
    }
}
else { Warn 'could not read an FFmpeg verdict from config check - check it by hand before -Apply' }

# =============================================================================================
# Creating. Nothing above this line has changed anything.
# =============================================================================================
Step 'Installing the build'
Note ("{0}  ->  {1}" -f $Staging, $Install)
Note 'Mirrored, so a file from an abandoned earlier attempt cannot survive into this one.'
Act 'create the install directory and mirror the staged build into it' {
    New-Item -ItemType Directory -Path $Install -Force | Out-Null
    robocopy $Staging $Install /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { Die 'the copy failed. Nothing else has been created.' }
    $global:LASTEXITCODE = 0
}

Step 'Creating the data directory'
Note 'The config, the accounts, the certificate, the event log, the clock history and the'
Note 'decode verdict all live here rather than in the install - which is what lets the install'
Note 'be a directory the recording account cannot write to.'
Act ("create {0}" -f $Data) { New-Item -ItemType Directory -Path $Data -Force | Out-Null }

if ($freshConfig) {
    Step 'Creating the config'
    Act ("config init, then storage.root = {0}" -f $Footage) {
        & $Probe config init | Out-Null
        if ($LASTEXITCODE -ne 0) { Die 'config init failed.' }

        # StorageTarget validates by actually writing a file, because share, NTFS and inherited
        # deny rules layer in ways that make inspecting permissions prove nothing.
        $set = & $Probe config set storage.root $Footage 2>&1
        if ($LASTEXITCODE -ne 0) { Die ("the footage root was refused: {0}" -f ($set -join ' ')) }
        Good ("storage.root = {0}, validated by writing a file to it" -f $Footage)
    }
}
else { Step 'Keeping the config that is already here'; Note $Config }

# Run from the install directory, always. The entry is built from the executable beside whatever
# installs it and a task stores an ABSOLUTE path, so an entry installed from anywhere else names
# a directory that may not be the one this site runs from - and Task Scheduler calls that healthy
# until the morning it runs.
if ($Autostart -ne 'none') {
    Step ("Arming both entries to start {0}" -f $(if ($Autostart -eq 'boot') { 'at boot, as SYSTEM' } else { 'when this account logs on' }))
    Note 'Run from the install directory, because a task stores an absolute path.'
    Note 'It refuses rather than guessing - a refusal here is this working, not this failing.'

    Act ("autostart --install{0}, for the recorder and the web app" -f $(if ($Autostart -eq 'logon') { ' --at-logon' } else { '' })) {
        $flag = if ($Autostart -eq 'logon') { '--at-logon' } else { $null }
        Push-Location $Install
        try {
            foreach ($role in @('recorder', 'web')) {
                # Not $args, which is an automatic variable and belongs to the scriptblock.
                $argv = @('autostart', '--install')
                if ($role -eq 'web') { $argv += '--web' }
                if ($flag) { $argv += $flag }

                & $Probe @argv
                if ($LASTEXITCODE -ne 0) {
                    Warn ("the {0} entry was refused - read it above. The install itself is fine." -f $role)
                }
                $global:LASTEXITCODE = 0
            }
        }
        finally { Pop-Location }
    }
}

# =============================================================================================
# Verify by asking the installed build, not by reporting that the copy worked.
# =============================================================================================
Step 'Verifying'

if (-not $Apply) {
    Write-Host '      would: run config check and config path from the installed build' -ForegroundColor DarkYellow
    Write-Host ''
    Write-Host '  Dry run complete. Nothing was created.' -ForegroundColor Yellow
    exit 0
}

# Asked of the installed binary rather than worked out here, because "which config does this
# actually read" is the question every other check in this script depends on being right about -
# and this is the one that caught a -Data parameter quietly configuring a different site.
$path = (& $Probe config path 2>&1 | ForEach-Object { $_.ToString() }) -join "`n"

if ($path -match [regex]::Escape($Config)) { Good ("the installed build resolves {0}, asked rather than assumed" -f $Config) }
else {
    Write-Host ''
    Write-Host $path -ForegroundColor Yellow
    Die ("the installed build does not resolve {0}. Everything above configured something else. Find out what is shadowing it - a stray opentrueview.json, or OPENTRUEVIEW_CONFIG - before going further." -f $Config)
}

$check = & $Probe config check 2>&1 | ForEach-Object { $_.ToString() }
$check | Select-Object -Last 25 | ForEach-Object { Write-Host ("      {0}" -f $_) -ForegroundColor DarkGray }

# =============================================================================================
Write-Host ''
Write-Host '  Installed. What is left is the part that is nobody else''s to decide:' -ForegroundColor Green
Write-Host ''
Write-Host '   1. Add the cameras.' -ForegroundColor White
Write-Host '        config add <ip> <user> <pass>          one at a time, or' -ForegroundColor Gray
Write-Host '        config add-subnet 192.168.20           sweep and add everything that answers' -ForegroundColor Gray
Write-Host ''
Write-Host '   2. Create the first administrator, at this machine.' -ForegroundColor White
Write-Host '        OpenTrueView.Web.exe                      then http://127.0.0.1:5087' -ForegroundColor Gray
Write-Host '      The first-run form is loopback-only by construction, which is what makes it safe.' -ForegroundColor DarkGray
Write-Host ''

if ($Autostart -eq 'none') {
    Write-Host '   3. Decide whether this comes back after a power cut, and at what cost.' -ForegroundColor White
    Write-Host '        autostart --install --at-logon        comes back when somebody signs in.' -ForegroundColor Gray
    Write-Host '                                              Needs nothing, and is the weaker one.' -ForegroundColor DarkGray
    Write-Host '        autostart --install                   comes back at boot, with nobody logged' -ForegroundColor Gray
    Write-Host '                                              in. Runs as SYSTEM, so every camera' -ForegroundColor DarkGray
    Write-Host '                                              password has to move to a scope any' -ForegroundColor DarkGray
    Write-Host '                                              account here can read:' -ForegroundColor DarkGray
    Write-Host '                                                config passwd all --rescope machine --apply' -ForegroundColor Gray
    Write-Host '      Run either FROM the install directory. It refuses rather than guessing.' -ForegroundColor DarkGray
    Write-Host '      That widening is a real trade and it is the site''s to make, which is why an' -ForegroundColor DarkGray
    Write-Host '      installer does not make it.' -ForegroundColor DarkGray
}
else {
    Write-Host '   3. Re-run autostart AFTER the cameras are added.' -ForegroundColor White
    Write-Host '        autostart                             what it would do now' -ForegroundColor Gray
    Write-Host '        autostart --install                   arm it, or be told what to move first' -ForegroundColor Gray
    Write-Host '      A start-up entry armed over no cameras is armed over nothing: the check that' -ForegroundColor DarkGray
    Write-Host '      would refuse it has nothing to refuse yet, and every camera added afterwards' -ForegroundColor DarkGray
    Write-Host '      takes a password SYSTEM cannot open. config add says so when it happens.' -ForegroundColor DarkGray
}

Write-Host ''
Write-Host '   4. Then check it, and believe the check rather than this message.' -ForegroundColor White
Write-Host '        config check --wire                    connects to every camera' -ForegroundColor Gray
Write-Host '        autostart                              elevated, or it says CANNOT TELL' -ForegroundColor Gray
Write-Host ''
Write-Host ("  To take all of this off again: {0}" -f (Join-Path $PSScriptRoot 'uninstall.ps1')) -ForegroundColor DarkGray
Write-Host ''
