# Installing Open True View on Linux

For **Debian 12 or 13** and **Ubuntu 22.04 or newer**, on a 64-bit PC (`amd64`) or a 64-bit ARM
board such as a Raspberry Pi 4 or 5 (`arm64`). Nothing else needs to be installed first.

## Install

On the machine that will record, run:

```bash
curl -fsSL https://github.com/ystudy/opentrueview_cams/releases/latest/download/install.sh | sudo sh
```

It ends by printing something like:

```
  ============================================================
   Open True View is ready to set up.

   From any computer on this network, open:
       https://192.168.1.40:5443

   Setup code:  K7MQ2-RT9XW
  ============================================================
```

Open that address in a browser on any computer on the same network. The browser will warn about
the certificate the first time. That is expected, because the recorder made its own certificate.
Continue past the warning, type the setup code, and the setup page takes you through the rest:

1. **Your account**: the administrator login.
2. **Storage**: which disk to record to, and how many days to keep.
3. **Cameras**: it searches the network and lists what it finds. Tick the cameras, give their
   login, and they are added.
4. **Recording**: movement clips only, or movement clips plus an all-day low-resolution copy.

Recording starts as soon as you finish.

**Lost the setup code?** Run `sudo opentrueview-setup-code` on the recorder. The code only works
until the first account is created.

## Recording to another disk

The recorder can only write to folders it has been given. To use a second disk, mount it first,
then run:

```bash
sudo opentrueview-add-storage /mnt/video
```

and choose the folder it prints on the setup page, or later under **Settings → Storage**. Run it
with no path to list the mounted disks.

## Day to day

| | |
|---|---|
| Is it running? | `systemctl status opentrueview-recorder opentrueview-web` |
| Its log | `journalctl -u opentrueview-recorder -f` |
| Console commands | `sudo opentrueview <command>`, for example `sudo opentrueview config list` |
| Certificate fingerprint | `sudo opentrueview cert` |
| Upgrade | run the install command again |

## Removing it

```bash
sudo apt remove opentrueview     # stops it; keeps settings, accounts and all video
sudo apt purge opentrueview      # also removes settings and accounts; video is still kept
```

Recorded video is never deleted by uninstalling. It stays in `/var/lib/opentrueview/footage`, or
the folder you chose, until you delete it yourself.

## What the package does

- Installs both programs to `/opt/opentrueview`, self-contained, so no .NET install is needed.
- Creates a `opentrueview` system account. Both services run as that account, sandboxed.
- Keeps settings, accounts, the HTTPS certificate and the camera-password key in
  `/etc/opentrueview`, readable by that account only.
- Starts `opentrueview-web` (HTTPS on port 5443) and `opentrueview-recorder`. The recorder waits
  quietly until setup is finished.
- If `ufw` or `firewalld` is active, it opens port 5443 to this machine's own local networks
  only.
- Camera passwords are stored encrypted. The key never leaves this machine.

## Building the package

From a clone of the repository, with the .NET 10 SDK and Python 3:

```bash
python3 deploy/linux/build-deb.py            # both architectures
python3 deploy/linux/build-deb.py --arch amd64 --version 1.0.0
```

The packages land in `dist/`. To publish a release, attach `dist/opentrueview_amd64.deb`,
`dist/opentrueview_arm64.deb` and `deploy/linux/install.sh` to a GitHub release. The install
command always fetches the latest release.

To install a package you built without publishing it:

```bash
sudo OPENTRUEVIEW_DEB=./opentrueview_amd64.deb sh deploy/linux/install.sh
```
