#!/usr/bin/env bash
# Build only the Git executable and its local helpers. No HTTP client, Perl, or GUI.
set -euo pipefail
target=${1:?expected x86_64 or aarch64}
sources=$(realpath "${2:?source directory}")
output=$(realpath -m "${3:?installation directory}")
build=$(mktemp -d)
trap 'rm -rf -- "$build"' EXIT
cd "$build"
tar -xf "$sources/git-2.56.1.tar.xz"
tar -xf "$sources/zlib-1.4.tar.xz"
cc="zig cc -target $target-linux-gnu.2.28"
jobs=${JOBS:-6}
(
    cd zlib-1.4
    CC="$cc" AR='zig ar' RANLIB='zig ranlib' ./configure --static --prefix="$build/z"
    make -j"$jobs" install
)
make -C git-2.56.1 -j"$jobs" git CC="$cc" AR='zig ar' HOST_CPU="$target" CFLAGS='-O2' LDFLAGS='-s' \
    ZLIB_PATH="$build/z" NO_CURL=1 NO_EXPAT=1 NO_GETTEXT=1 NO_OPENSSL=1 NO_RUST=1 \
    NO_PERL=1 NO_PYTHON=1 NO_TCLTK=1 RUNTIME_PREFIX=1 prefix=/usr/local
install -Dm755 git-2.56.1/git "$output/bin/git"
install -Dm644 git-2.56.1/templates/info/exclude "$output/share/git-core/templates/info/exclude"
