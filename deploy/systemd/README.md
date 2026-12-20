# Running OpenTrueView on Linux

> **Superseded for installing, 2026-12-20.** Install with the package instead - see
> [`../linux/README.md`](../linux/README.md). It does every step below, and the setup wizard in
> the browser replaces the console steps. This file stays as the account of what the units do
> and why; the units themselves are shipped by the package unchanged except where noted there.

Item 7 of the Linux plan in `CLAUDE.md`.

**What has been verified, and what has not.** OpenTrueView itself now runs on Linux: WSL 2 with Ubuntu
26.04 was set up on the NVR host on 2026-08-21, mirrored onto the camera VLAN, and there the
self-test passes 424 of 424, `config check` passes against the fleet, and `OpenTrueView.Web` serves
from an arbitrary working directory. That first run found three real defects — see "What running
it found" in CLAUDE.md — so the exercise was worth doing and the same scepticism applies to what
is left.

**The unit files themselves have not been loaded by systemd.** WSL does not run the units, so
every `systemctl` line below is unexercised, as is the `EnvironmentFile` path for camera
passwords. The `ExecStart` binaries, the config pinning and the refusals they rely on have all
been run by hand. Treat the units as reviewed rather than tested, and the first two sections as
the ones that can lose something.

Four units:

| | |
|---|---|
| `opentrueview-recorder.service` | the recorder: motion clips and the continuous substream tier |
| `opentrueview-web.service` | the wall, the archive and the review timeline, over HTTPS |
| `opentrueview-clocks.service` | re-seeds the camera clocks that drift |
| `opentrueview-clocks.timer` | runs the above daily at 04:30 |

## The two paths, and why they are two

```
/etc/opentrueview/          opentrueview.json, users.json, web-cert.pfx, events.jsonl,
                        clocks.jsonl, decode.json  — everything resolves *beside* the config
/var/lib/opentrueview/      the footage root: several terabytes of video
```

They are separate constants in the code and separate `ReadWritePaths` entries in the units,
because footage does not belong in a configuration directory. `CommonApplicationData` — the
Windows answer — is `/usr/share` here, which is root-only, so an install there could not write
its own camera list.

**In practice the footage root will not be `/var/lib/opentrueview/footage`**, because that is on the
system volume and this project's standing advice is that footage does not go on the OS drive.
Point it at the recording volume's mount:

```bash
sudo -u opentrueview /opt/opentrueview/OpenTrueView.Probe config set storage.root /srv/footage
```

`config set storage.root` validates by **actually writing a file** rather than by inspecting
permissions, and reports footage left behind at the old root — which retention would otherwise
silently stop expiring. If the footage volume is a separate mount, add it to `ReadWritePaths` in
`opentrueview-recorder.service` and `opentrueview-web.service`; `ProtectSystem=strict` makes everything
not named there read-only, and a recorder that cannot write is a recorder that reports failures
all night.

## Install

```bash
# The ASP.NET Core runtime pulls the base .NET runtime in with it, so one package covers both
# projects - the publish is framework-dependent. Verified on Ubuntu 26.04: 10.0.11 and 8.0.1,
# both straight out of the distribution's own repositories, no Microsoft feed needed.
#
# ffmpeg is a subprocess and is never linked - note that a distribution package may be an
# --enable-gpl build, which is fine to invoke and carries obligations only if ever shipped
# alongside the product. See "Hard constraints" in CLAUDE.md.
sudo apt install aspnetcore-runtime-10.0 ffmpeg

sudo useradd --system --home /var/lib/opentrueview --shell /usr/sbin/nologin opentrueview
sudo install -d -o opentrueview -g opentrueview -m 0750 /etc/opentrueview /var/lib/opentrueview

# Published from the repo:
#   dotnet publish OpenTrueView.Probe -r linux-x64 --self-contained false
#   dotnet publish OpenTrueView.Web   -r linux-x64 --self-contained false
#
# Onto a real Linux filesystem, never left on a mounted Windows drive: DrvFs and similar do not
# carry Unix permissions, so the 0600 that protects users.json and the certificate's private key
# would silently mean nothing there.
sudo install -d /opt/opentrueview
sudo cp -r OpenTrueView.Probe/bin/Release/net10.0/linux-x64/publish/* /opt/opentrueview/
sudo cp -r OpenTrueView.Web/bin/Release/net10.0/linux-x64/publish/*   /opt/opentrueview/

# Copied off a Windows filesystem, nothing carries an executable bit.
sudo chmod +x /opt/opentrueview/OpenTrueView.Probe /opt/opentrueview/OpenTrueView.Web

sudo cp deploy/systemd/opentrueview-*.service deploy/systemd/opentrueview-*.timer /etc/systemd/system/
sudo systemctl daemon-reload
```

Then, **before enabling anything**:

```bash
sudo -u opentrueview OPENTRUEVIEW_CONFIG=/etc/opentrueview/opentrueview.json /opt/opentrueview/OpenTrueView.Probe selftest
sudo -u opentrueview OPENTRUEVIEW_CONFIG=/etc/opentrueview/opentrueview.json /opt/opentrueview/OpenTrueView.Probe config path
```

The self-test is first because it is the only step that answers anything without a fleet in front
of it, and because two of its checks — the 0600 file mode and the `/usr/` path rule — only execute
off Windows and have therefore never run anywhere. `config path` is how to confirm the service
environment is reading the file you think it is; run it **as the service user**, once, before
trusting any of the units.

## Camera passwords: the one thing that is worse here

There is no DPAPI on Linux, so `Secret.Protect` has nothing to encrypt with. Since 2026-08-21 it
**refuses** rather than quietly writing a plaintext password into `opentrueview.json` — a file that
gets copied between machines and pasted into support tickets. The answer is the `env` encoding,
which stores the *name* of an environment variable:

```bash
sudo -u opentrueview /opt/opentrueview/OpenTrueView.Probe config passwd cam-22 --env CAM_PASS_HIK
```

and then, in `/etc/opentrueview/camera-passwords.env`, which the units pull in through
`EnvironmentFile=`:

```
CAM_PASS_HIK=the-real-one
```

```bash
sudo chown opentrueview:opentrueview /etc/opentrueview/camera-passwords.env
sudo chmod 0600 /etc/opentrueview/camera-passwords.env
```

That file is the plaintext this arrangement exists to keep out of `opentrueview.json`, so its mode is
the whole of its protection. A secrets manager that injects the same variables is strictly better
and needs no change here.

Two notes. An **empty** password is a real value and not a missing one — the four Reolinks on this
fleet genuinely have none — so it is stored directly and never refused; those cameras need no
entry in this file at all. And `--plaintext` exists for somebody who means it, which is a decision
rather than a default.

## Putting the web app on the network

Two things gate it, and both are refusals rather than warnings:

```bash
# 1. An administrator has to exist. Created from the machine itself, which is safe exactly
#    because anyone standing there can already read the config and run the recorder.
sudo -u opentrueview /opt/opentrueview/OpenTrueView.Probe users add <name> admin

# 2. Off loopback it will not serve plain HTTP. The unit already says https://, and the
#    certificate makes itself the first time it starts.
sudo systemctl enable --now opentrueview-web
sudo -u opentrueview /opt/opentrueview/OpenTrueView.Probe cert
```

Read that fingerprint **at the console** and compare it to what the browser shows. Not in the
browser being served the page: if something were sitting between you and this machine, it would be
serving you that page too.

The firewall rule, scoped — always scoped, because a host with internet egress that opens a port
without a source has opened it to everybody:

```bash
sudo ufw allow from 192.168.20.0/24 to any port 5443 proto tcp
```

`/machine.html` prints the right line for whichever of ufw, firewalld or nftables is installed,
and `OpenTrueView.Probe machine` says the same at the console.

## The clock timer

```bash
sudo systemctl enable --now opentrueview-clocks.timer
systemctl list-timers opentrueview-clocks
```

It re-seeds anything more than five seconds out and leaves the rest alone, so daily is enough and
more often is pointless. For it to be worth anything this host has to answer NTP for the cameras,
which needs chrony — **systemd-timesyncd cannot serve time, it is an SNTP client** — with the
camera subnet allowed:

```bash
sudo apt install chrony
echo 'allow 192.168.20.0/24' | sudo tee -a /etc/chrony/chrony.conf
sudo systemctl restart chronyd
sudo ufw allow from 192.168.20.0/24 to any port 123 proto udp
```

Check that config does not also carry `port 0`, which some distributions ship to make chrony
client-only and which silently outranks the `allow`. `config time --apply` probes the server over
SNTP before writing anything and refuses to point cameras at one that did not answer, which is
the failure this guards against: a camera cannot tell you its time source is unreachable — it
stays wrong and says nothing.

## Starting the recorder

```bash
sudo systemctl enable --now opentrueview-recorder
journalctl -u opentrueview-recorder -f
```

`Restart=always` is the outer supervisor; the recorder has its own per-camera one inside it, which
backs off and resets only after a camera has survived two minutes. `TimeoutStopSec=60s` is
generous on purpose: `SIGTERM` runs the clean-shutdown path that closes every open clip and
flushes every open segment, and on a fourteen-camera fleet that is up to twenty-eight files.

**Check it afterwards with OpenTrueView's own `autostart`**, which reads back what systemd thinks
rather than what the copy above was meant to do:

```bash
sudo -u opentrueview /opt/opentrueview/OpenTrueView.Probe autostart
```

It reports and never installs off Windows — loading a unit needs root and a file copied into
`/etc/systemd/system`, and neither is something OpenTrueView should do behind somebody's back. It is
also the honest position given the note at the top of this file: these units have never been
loaded by systemd, so an installer for them written on this project could not have been tried on
this project. `autostart` will say `enabled` once they have been, and will say so from
`systemctl` rather than from an assumption.

**On Windows the same command installs a scheduled task**, and there it refuses when the entry
would run as an account the fleet's camera passwords will not open for. That refusal has a Linux
counterpart worth knowing about before the first real install here: off Windows the passwords come
from `EnvironmentFile=` above, so the equivalent mistake is a unit that starts before that file is
readable by the service user, or one whose variables are named differently from what
`config passwd <camera> --env VAR` recorded. `config check` names both, per camera.
