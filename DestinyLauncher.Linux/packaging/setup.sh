#!/bin/sh
# Standalone desktop installer. tools/package-linux.sh appends the exact release .deb.
set -eu
PATH=/usr/bin:/bin
export PATH
umask 077

install_destiny() {
    if [ "$(dpkg --print-architecture)" != '@ARCH@' ]; then
        echo 'Este paquete de Destiny Launcher es para @ARCH@. Descarga la arquitectura correcta.' >&2
        return 1
    fi
    if [ -z "${DISPLAY:-}" ] || ! command -v pkexec >/dev/null; then
        echo 'Se necesita un escritorio con X11 o XWayland y pkexec. También puedes instalar el .deb con APT.' >&2
        return 1
    fi
    # Use a private directory. No root process is needed to unpack or display the UI.
    stage=$(mktemp -d /tmp/destiny-setup.XXXXXXXX)
    trap 'rm -rf -- "$stage"' EXIT
    trap 'exit 1' HUP INT TERM
    package=$stage/destiny-launcher.deb
    tail -n +@LINE@ -- "$0" > "$package"
    if ! printf '%s  %s\n' '@SHA256@' "$package" | sha256sum -c --status; then
        echo 'Descarga incompleta o dañada. Vuelve a descargar el instalador.' >&2
        return 1
    fi
    dpkg-deb -x "$package" "$stage"
    status=0
    "$stage/opt/destiny-launcher/DestinyLauncher.Linux" --setup || status=$?
    case "$status" in
        0) return 0 ;;
        10) cd "$HOME"; /usr/bin/destiny-launcher </dev/null >/dev/null 2>&1 & ;;
        *) echo 'No se pudo abrir el asistente. Puedes usar el paquete .deb con APT.' >&2; return "$status" ;;
    esac
}
install_destiny
exit $?
