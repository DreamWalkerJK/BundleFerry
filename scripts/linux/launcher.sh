#!/usr/bin/env bash
set -euo pipefail
dir=$(dirname "$(readlink -f -- "$0")")
if [[ ${1:-} == --uninstall ]]; then
    unset BUNDLEFERRY_PREFIX
    if [[ $dir != "$(readlink -f -- "$HOME/.local/opt/bundleferry" || true)" ]]; then
        export BUNDLEFERRY_PREFIX="${dir%/opt/bundleferry}"
    fi
    exec bash "$dir/install.sh" --uninstall
fi
export FONTCONFIG_FILE="$dir/fonts.conf"
exec "$dir/BundleFerry.Linux" "$@"
