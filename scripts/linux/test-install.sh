#!/usr/bin/env bash
# Verify an actual release in an isolated user installation, including failure paths.
set -euo pipefail
file=$(realpath "${1:?expected the path to BundleFerry-linux-offline.run}")
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
export BUNDLEFERRY_PREFIX="$scratch/中文 & spaces"
bin="$BUNDLEFERRY_PREFIX/bin/bundleferry"
app="$BUNDLEFERRY_PREFIX/opt/bundleferry"
menu="$BUNDLEFERRY_PREFIX/share/applications/bundleferry.desktop"
unset DISPLAY

bash "$file" --check
[[ ! -e $bin && ! -e $menu && ! -e $app ]]
mkdir -p "$(dirname "$bin")"
echo 'keep' > "$bin"
if bash "$file"; then exit 1; fi
[[ $(cat "$bin") == keep && ! -e $app ]]
rm -- "$bin"

bash "$file"
[[ -x $bin && -x $app/git/bin/git && -r $menu && -s $app/fonts/NotoSansCJKsc-Regular.otf ]]
if command -v desktop-file-validate >/dev/null; then desktop-file-validate "$menu"; fi
"$bin" --check
touch "$scratch/local.bundle"
bash "$file"
head -c -32 "$file" > "$scratch/damaged.run"
if bash "$scratch/damaged.run"; then exit 1; fi
"$bin" --check
"$bin" --uninstall
[[ ! -e $app && ! -L $bin && ! -e $menu && -e $scratch/local.bundle ]]
echo 'BundleFerry installer checks passed.'
