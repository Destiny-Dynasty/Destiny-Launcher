#!/usr/bin/env bash
# Installs disposable packages in the package database of an ephemeral CI runner.
set -euo pipefail
[[ "${GITHUB_ACTIONS:-}" == true && "${RUNNER_ENVIRONMENT:-}" == github-hosted ]]
root=$(mktemp -d)
trap 'rm -rf -- "$root"' EXIT
arch=$(dpkg --print-architecture)
helper="$PWD/DestinyLauncher.Linux/packaging/install-update"

build_fixture() {
    local version=$1
    local path="$root/fixture-$version"
    mkdir -p "$path/DEBIAN" "$path/opt/destiny-launcher"
    cat > "$path/DEBIAN/control" <<EOF
Package: destiny-launcher
Version: $version
Architecture: $arch
Maintainer: Destiny Launcher CI
Description: Disposable upgrade test
EOF
    install -m 0755 "$helper" "$path/opt/destiny-launcher/install-update"
    printf '%s\n' "$version" > "$path/opt/destiny-launcher/version-fixture"
    dpkg-deb --build --root-owner-group "$path" "$root/$version.deb"
}

build_fixture 1.3.1
build_fixture 1.3.2
sudo dpkg -i "$root/1.3.1.deb"
mkdir -p "$HOME/.local/share/DestinyLauncher" "$HOME/.minecraft/versions/DestinyDynasty/saves"
echo keep-settings > "$HOME/.local/share/DestinyLauncher/upgrade-fixture"
echo keep-world > "$HOME/.minecraft/versions/DestinyDynasty/saves/upgrade-fixture"
install=/opt/destiny-launcher/install-update
old_hash=$(sha256sum "$root/1.3.1.deb" | cut -d' ' -f1)
next_hash=$(sha256sum "$root/1.3.2.deb" | cut -d' ' -f1)
if sudo "$install" "$root/1.3.2.deb" "$old_hash" 1.3.2; then
    echo "Accepted a changed package" >&2
    exit 1
fi
test "$(dpkg-query -W -f='${Version}' destiny-launcher)" = 1.3.1
sudo "$install" "$root/1.3.2.deb" "$next_hash" 1.3.2
test "$(dpkg-query -W -f='${Version}' destiny-launcher)" = 1.3.2
test "$(cat /opt/destiny-launcher/version-fixture)" = 1.3.2
test "$(cat "$HOME/.local/share/DestinyLauncher/upgrade-fixture")" = keep-settings
test "$(cat "$HOME/.minecraft/versions/DestinyDynasty/saves/upgrade-fixture")" = keep-world
sudo "$install" "$root/1.3.2.deb" "$next_hash" 1.3.2
if sudo "$install" "$root/1.3.1.deb" "$old_hash" 1.3.1; then
    echo "Accepted a downgrade" >&2
    exit 1
fi
for candidate in '2.0.0~beta.2' '2.0.0~beta.10' '2.0.0'; do
    build_fixture "$candidate"
    digest=$(sha256sum "$root/$candidate.deb" | cut -d' ' -f1)
    sudo "$install" "$root/$candidate.deb" "$digest" "$candidate"
    test "$(cat /opt/destiny-launcher/version-fixture)" = "$candidate"
done
echo "PASS: in-place APT upgrade, hash verification, retry, downgrade rejection and retained player files."
