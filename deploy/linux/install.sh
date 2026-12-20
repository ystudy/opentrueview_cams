#!/bin/sh
# Installs Open True View on Debian or Ubuntu.
#
#   curl -fsSL https://github.com/ystudy/opentrueview_cams/releases/latest/download/install.sh | sudo sh
#
# Downloads the package for this machine's architecture from the latest release and installs it
# with apt, which also pulls in ffmpeg. The package does the rest and ends by printing the
# address to open and the setup code. Run it again to upgrade.
#
# OPENTRUEVIEW_DEB=/path/to/opentrueview_amd64.deb installs a local file instead of downloading.
set -e

RELEASES=${OPENTRUEVIEW_RELEASES:-https://github.com/ystudy/opentrueview_cams/releases/latest/download}

say() { printf '%s\n' "$*"; }
die() { printf 'Open True View install: %s\n' "$*" >&2; exit 1; }

[ "$(id -u)" = 0 ] || die "run this as root, for example:  curl -fsSL <url> | sudo sh"
command -v apt-get >/dev/null 2>&1 || die "this installer is for Debian and Ubuntu (apt was not found)."
command -v systemctl >/dev/null 2>&1 || die "systemd is required."

arch=$(dpkg --print-architecture)
case "$arch" in
  amd64|arm64) ;;
  *) die "no package for '$arch' yet - only amd64 (64-bit PC) and arm64 (e.g. Raspberry Pi 4/5, 64-bit OS)." ;;
esac

deb=${OPENTRUEVIEW_DEB:-}
if [ -z "$deb" ]; then
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  deb="$work/opentrueview_$arch.deb"
  say "Downloading Open True View for $arch ..."
  if command -v curl >/dev/null 2>&1; then
    curl -fL --progress-bar -o "$deb" "$RELEASES/opentrueview_$arch.deb" || die "download failed."
  elif command -v wget >/dev/null 2>&1; then
    wget -q --show-progress -O "$deb" "$RELEASES/opentrueview_$arch.deb" || die "download failed."
  else
    die "need curl or wget to download the package."
  fi
  # apt runs as the _apt user and must be able to read the file.
  chmod 0755 "$work"; chmod 0644 "$deb"
fi

# apt only treats an argument as a file when it looks like a path.
case "$deb" in /*|./*|../*) ;; *) deb="./$deb" ;; esac
[ -f "$deb" ] || die "no package at $deb"

say "Installing (this also installs ffmpeg if it is missing) ..."
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq || true
apt-get install -y -qq "$deb"
