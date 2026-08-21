# Running CamWatch on Linux

Item 7 of the Linux plan in `CLAUDE.md`. **None of this has been run** — there is no Linux on the
NVR host and the camera VLAN is isolated, so item 8 (actually running the self-test and
`config check` on a box on `192.168.20.0/24`) is what will settle whether any of it is right.
Treat every step here as unverified, and the first two as the ones that can lose something.

Four units:

| | |
|---|---|
| `camwatch-recorder.service` | the recorder: motion clips and the continuous substream tier |
| `camwatch-web.service` | the wall, the archive and the review timeline, over HTTPS |
| `camwatch-clocks.service` | re-seeds the camera clocks that drift |
| `camwatch-clocks.timer` | runs the above daily at 04:30 |

## The two paths, and why they are two

```
/etc/camwatch/          camwatch.json, users.json, web-cert.pfx, events.jsonl,
                        clocks.jsonl, decode.json  — everything resolves *beside* the config
/var/lib/camwatch/      the footage root: several terabytes of video
```

They are separate constants in the code and separate `ReadWritePaths` entries in the units,
because footage does not belong in a configuration directory. `CommonApplicationData` — the
Windows answer — is `/usr/share` here, which is root-only, so an install there could not write
its own camera list.

**In practice the footage root will not be `/var/lib/camwatch/footage`**, because that is on the
system volume and this project's standing advice is that footage does not go on the OS drive.
Point it at the recording volume's mount:

```bash
sudo -u camwatch /opt/camwatch/CamWatch.Probe config set storage.root /srv/footage
```

`config set storage.root` validates by **actually writing a file** rather than by inspecting
permissions, and reports footage left behind at the old root — which retention would otherwise
silently stop expiring. If the footage volume is a separate mount, add it to `ReadWritePaths` in
`camwatch-recorder.service` and `camwatch-web.service`; `ProtectSystem=strict` makes everything
not named there read-only, and a recorder that cannot write is a recorder that reports failures
all night.

## Install

```bash
# ffmpeg has to be on PATH. It is used as a subprocess and never linked - note that a
# distribution package may be an --enable-gpl build, which is fine to invoke and carries
# obligations if ever shipped alongside the product. See "Hard constraints" in CLAUDE.md.
sudo apt install ffmpeg

sudo useradd --system --home /var/lib/camwatch --shell /usr/sbin/nologin camwatch
sudo install -d -o camwatch -g camwatch -m 0750 /etc/camwatch /var/lib/camwatch

# Published from the repo:
#   dotnet publish CamWatch.Probe -r linux-x64 --self-contained false
#   dotnet publish CamWatch.Web   -r linux-x64 --self-contained false
sudo install -d /opt/camwatch
sudo cp -r CamWatch.Probe/bin/Release/net10.0/linux-x64/publish/* /opt/camwatch/
sudo cp -r CamWatch.Web/bin/Release/net10.0/linux-x64/publish/*   /opt/camwatch/

sudo cp deploy/systemd/camwatch-*.service deploy/systemd/camwatch-*.timer /etc/systemd/system/
sudo systemctl daemon-reload
```

Then, **before enabling anything**:

```bash
sudo -u camwatch CAMWATCH_CONFIG=/etc/camwatch/camwatch.json /opt/camwatch/CamWatch.Probe selftest
sudo -u camwatch CAMWATCH_CONFIG=/etc/camwatch/camwatch.json /opt/camwatch/CamWatch.Probe config path
```

The self-test is first because it is the only step that answers anything without a fleet in front
of it, and because two of its checks — the 0600 file mode and the `/usr/` path rule — only execute
off Windows and have therefore never run anywhere. `config path` is how to confirm the service
environment is reading the file you think it is; run it **as the service user**, once, before
trusting any of the units.

## Camera passwords: the one thing that is worse here

There is no DPAPI on Linux, so `Secret.Protect` has nothing to encrypt with. Since 2026-08-21 it
**refuses** rather than quietly writing a plaintext password into `camwatch.json` — a file that
gets copied between machines and pasted into support tickets. The answer is the `env` encoding,
which stores the *name* of an environment variable:

```bash
sudo -u camwatch /opt/camwatch/CamWatch.Probe config passwd cam-22 --env CAM_PASS_HIK
```

and then, in `/etc/camwatch/camera-passwords.env`, which the units pull in through
`EnvironmentFile=`:

```
CAM_PASS_HIK=the-real-one
```

```bash
sudo chown camwatch:camwatch /etc/camwatch/camera-passwords.env
sudo chmod 0600 /etc/camwatch/camera-passwords.env
```

That file is the plaintext this arrangement exists to keep out of `camwatch.json`, so its mode is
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
sudo -u camwatch /opt/camwatch/CamWatch.Probe users add <name> admin

# 2. Off loopback it will not serve plain HTTP. The unit already says https://, and the
#    certificate makes itself the first time it starts.
sudo systemctl enable --now camwatch-web
sudo -u camwatch /opt/camwatch/CamWatch.Probe cert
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
and `CamWatch.Probe machine` says the same at the console.

## The clock timer

```bash
sudo systemctl enable --now camwatch-clocks.timer
systemctl list-timers camwatch-clocks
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
sudo systemctl enable --now camwatch-recorder
journalctl -u camwatch-recorder -f
```

`Restart=always` is the outer supervisor; the recorder has its own per-camera one inside it, which
backs off and resets only after a camera has survived two minutes. `TimeoutStopSec=60s` is
generous on purpose: `SIGTERM` runs the clean-shutdown path that closes every open clip and
flushes every open segment, and on a fourteen-camera fleet that is up to twenty-eight files.
