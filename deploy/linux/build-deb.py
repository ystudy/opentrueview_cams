#!/usr/bin/env python3
"""
Builds the Open True View Debian package: one .deb per architecture, installable on Debian 12/13
and Ubuntu 22.04+ with nothing else set up first.

    python deploy/linux/build-deb.py                 # amd64 and arm64, version from git
    python deploy/linux/build-deb.py --arch amd64 --version 1.0.0

Runs on Windows or Linux - only the .NET SDK and Python 3 are needed. It does not call dpkg-deb:
a .deb is an `ar` archive of three members, and writing it here means file modes and ownership
come from this script rather than from whatever filesystem the build ran on (NTFS has no
executable bit, which is exactly how a package built on Windows would otherwise ship binaries
that cannot run).

What goes in:
  /opt/opentrueview/                 both programs, self-contained (no .NET install needed)
  /lib/systemd/system/               the four units from deploy/systemd
  /usr/bin/opentrueview*             the console wrapper and the two setup helpers
  DEBIAN/                            control, postinst, prerm, postrm, conffiles (none)

Output: dist/opentrueview_<version>_<arch>.deb, plus an unversioned copy that the one-line
installer downloads (opentrueview_<arch>.deb).
"""
import argparse
import io
import os
import shutil
import subprocess
import sys
import tarfile
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
LINUX = os.path.join(ROOT, "deploy", "linux")
UNITS = os.path.join(ROOT, "deploy", "systemd")
DIST = os.path.join(ROOT, "dist")

RIDS = {"amd64": "linux-x64", "arm64": "linux-arm64"}

# The two native libraries a self-contained .NET app with InvariantGlobalization still loads:
# OpenSSL (TLS for the web app, AES-GCM for the password store) and zlib. ffmpeg is the
# recorder's own runtime dependency. Debian 13 renamed libssl3 to libssl3t64.
DEPENDS = "ffmpeg, libssl3t64 | libssl3, zlib1g, ca-certificates, iproute2, util-linux, passwd, systemd"


def version_from_git():
    """A tag like v1.2.0 gives 1.2.0 (1.2.0+3.gabc1234 past it); no tag gives 0.<commits>+g<hash>."""
    def git(*args):
        return subprocess.check_output(["git", *args], cwd=ROOT, text=True, stderr=subprocess.DEVNULL).strip()
    try:
        dirty = ".dirty" if git("status", "--porcelain") else ""
        try:
            tag = git("describe", "--tags", "--abbrev=7")          # v1.2.0 or v1.2.0-3-gabc1234
            base, _, rest = tag.lstrip("v").partition("-")
            if base[:1].isdigit():
                return base + ("+" + rest.replace("-", ".") if rest else "") + dirty
        except subprocess.CalledProcessError:
            pass
        return f"0.{git('rev-list', '--count', 'HEAD')}+g{git('rev-parse', '--short=7', 'HEAD')}{dirty}"
    except Exception:
        return "0.0.0"


def publish(rid, out):
    if os.path.exists(out):
        shutil.rmtree(out)
    for project in ("OpenTrueView.Probe", "OpenTrueView.Web"):
        subprocess.check_call([
            "dotnet", "publish", os.path.join(ROOT, project),
            "-c", "Release", "-r", rid, "--self-contained", "true",
            "-p:PublishSingleFile=false", "-p:DebugType=none", "-p:GenerateDocumentationFile=false",
            "-o", out, "--nologo", "-v", "quiet"])
    # The web app refuses to start without its pages; check the publish carried them.
    for must in ("OpenTrueView.Probe", "OpenTrueView.Web",
                 os.path.join("wwwroot", "login.html"), os.path.join("wwwroot", "setup.html")):
        if not os.path.exists(os.path.join(out, must)):
            sys.exit(f"publish for {rid} is missing {must}")


def lf(path):
    with open(path, "rb") as f:
        return f.read().replace(b"\r\n", b"\n")


class Tree:
    """A tar.gz built in memory, with every mode and owner stated rather than inherited."""

    def __init__(self):
        self.buf = io.BytesIO()
        self.tar = tarfile.open(fileobj=self.buf, mode="w:gz", format=tarfile.GNU_FORMAT)
        self.dirs = set()
        self.mtime = int(os.environ.get("SOURCE_DATE_EPOCH", time.time()))

    def _info(self, name, kind, mode, size=0):
        info = tarfile.TarInfo("./" + name.lstrip("/"))
        info.type, info.mode, info.size = kind, mode, size
        info.uid = info.gid = 0
        info.uname = info.gname = "root"
        info.mtime = self.mtime
        return info

    def dir(self, name):
        name = name.strip("/")
        if not name or name in self.dirs:
            return
        parent = os.path.dirname(name)
        if parent:
            self.dir(parent)
        self.dirs.add(name)
        self.tar.addfile(self._info(name + "/", tarfile.DIRTYPE, 0o755))

    def file(self, name, data, mode=0o644):
        self.dir(os.path.dirname(name.strip("/")))
        self.tar.addfile(self._info(name, tarfile.REGTYPE, mode, len(data)), io.BytesIO(data))

    def close(self):
        self.tar.close()
        return self.buf.getvalue()


def installed_size_kb(tree_dir):
    total = 0
    for base, _, files in os.walk(tree_dir):
        for f in files:
            total += os.path.getsize(os.path.join(base, f))
    return total // 1024 + 64


def ar(members):
    out = io.BytesIO()
    out.write(b"!<arch>\n")
    for name, data in members:
        header = f"{name:<16}{int(time.time()):<12}{0:<6}{0:<6}{'100644':<8}{len(data):<10}`\n"
        out.write(header.encode("ascii"))
        out.write(data)
        if len(data) % 2:
            out.write(b"\n")
    return out.getvalue()


def build(arch, version):
    rid = RIDS[arch]
    staging = os.path.join(DIST, "publish", rid)
    print(f"publishing {rid} ...", flush=True)
    publish(rid, staging)

    data = Tree()

    # The programs. Everything executable that .NET puts at the top of a publish is one of the
    # two apphosts; createdump is the runtime's crash helper and wants the bit too.
    executables = {"OpenTrueView.Probe", "OpenTrueView.Web", "createdump"}
    for base, dirs, files in os.walk(staging):
        dirs.sort()
        for f in sorted(files):
            full = os.path.join(base, f)
            rel = os.path.relpath(full, staging).replace(os.sep, "/")
            mode = 0o755 if rel in executables else 0o644
            with open(full, "rb") as fh:
                data.file(f"opt/opentrueview/{rel}", fh.read(), mode)

    for unit in sorted(os.listdir(UNITS)):
        if unit.endswith((".service", ".timer")):
            data.file(f"lib/systemd/system/{unit}", lf(os.path.join(UNITS, unit)))

    for tool in sorted(os.listdir(os.path.join(LINUX, "bin"))):
        data.file(f"usr/bin/{tool}", lf(os.path.join(LINUX, "bin", tool)), 0o755)

    data.file("usr/share/doc/opentrueview/README.md", lf(os.path.join(LINUX, "README.md")))

    control = (
        "Package: opentrueview\n"
        f"Version: {version}\n"
        f"Architecture: {arch}\n"
        "Maintainer: Open True View <5460786+ystudy@users.noreply.github.com>\n"
        f"Installed-Size: {installed_size_kb(staging)}\n"
        f"Depends: {DEPENDS}\n"
        "Section: video\n"
        "Priority: optional\n"
        "Homepage: https://opentrueview.com\n"
        "Description: Self-hosted video recorder for IP cameras\n"
        " Open True View finds the cameras on your network, records motion clips\n"
        " (and optionally a continuous low-resolution copy), and serves a live\n"
        " view, clip archive and review timeline in the browser. After installing,\n"
        " open the address it prints and finish setting up in the browser.\n"
    )

    meta = Tree()
    meta.file("control", control.encode())
    for script in ("postinst", "prerm", "postrm"):
        meta.file(script, lf(os.path.join(LINUX, "debian", script)), 0o755)

    deb = ar([("debian-binary", b"2.0\n"), ("control.tar.gz", meta.close()), ("data.tar.gz", data.close())])

    os.makedirs(DIST, exist_ok=True)
    versioned = os.path.join(DIST, f"opentrueview_{version}_{arch}.deb")
    with open(versioned, "wb") as f:
        f.write(deb)
    shutil.copyfile(versioned, os.path.join(DIST, f"opentrueview_{arch}.deb"))
    print(f"  wrote {os.path.relpath(versioned, ROOT)}  ({len(deb) / 1e6:.1f} MB)")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--arch", choices=sorted(RIDS), action="append")
    parser.add_argument("--version")
    args = parser.parse_args()

    version = args.version or version_from_git()
    for arch in args.arch or sorted(RIDS):
        build(arch, version)


if __name__ == "__main__":
    main()
