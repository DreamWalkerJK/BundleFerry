#!/usr/bin/env bash
# Run on a Linux build machine with .NET 10, Zig, make, curl, dpkg-deb and GNU tar.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/artifacts"
cache=${BUNDLEFERRY_CACHE:-"$out/linux-cache"}
mkdir -p "$out" "$cache"
cache=$(realpath "$cache")
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
runtime=10.0.16
label=BundleFerry-linux-offline.run
common="$tmp/common"
licenses="$common/licenses"
mkdir -p "$common/fonts" "$licenses/git-source"

fetch() {
    local file="$cache/$1" url=$2 expected=$3
    if [[ ! -f $file ]]; then
        curl -fSL --retry 3 --output "$tmp/download" "$url"
        printf '%s  %s\n' "$expected" "$tmp/download" | sha256sum -c - >/dev/null
        mv -- "$tmp/download" "$file"
    fi
    printf '%s  %s\n' "$expected" "$file" | sha256sum -c -
}

fetch git-2.56.1.tar.xz https://www.kernel.org/pub/software/scm/git/git-2.56.1.tar.xz \
    f0b0bf89264b9bd2e1c640363e7529643989da76281600473c50745cd34a607f
fetch zlib-1.4.tar.xz https://zlib.net/zlib-1.4.tar.xz \
    4f11c512053d7bab8d9e9b89bde3575add3e4c50a383b42ef6cb837035fc5a7c
raw=https://raw.githubusercontent.com
fetch NotoSansCJKsc-Regular.otf "$raw/notofonts/noto-cjk/Sans2.004/Sans/OTF/SimplifiedChinese/NotoSansCJKsc-Regular.otf" \
    2c76254f6fc379fddfce0a7e84fb5385bb135d3e399294f6eeb6680d0365b74b
fetch OFL.txt "$raw/notofonts/noto-cjk/Sans2.004/LICENSE" \
    6a73f9541c2de74158c0e7cf6b0a58ef774f5a780bf191f2d7ec9cc53efe2bf2
fetch Avalonia-LICENSE.txt "$raw/AvaloniaUI/Avalonia/12.1.2/licence.md" \
    213814d306090074d234d760239ff0f67eb9b8d20eefb4d5631bb39dbe0b769b
fetch MicroCom-LICENSE.txt "$raw/kekekeks/MicroCom/76785efcafd91b5902fd19dd11145f6dd655b7b4/LICENSE" \
    6ee769c9ac4dac9abb16b98b1341e9528ff9f4ab685481410d3376d14148f3a9
fetch DBus-LICENSE.txt "$raw/tmds/Tmds.DBus/b4a7fed0b878f74cb54f7cca84d2889af4e596ba/COPYING" \
    aca3b49277abcc7886ccb2f115603a9f5b15fc3f96019a10c00f2974098b210c
pool=https://deb.debian.org/debian/pool/main
fetch libice6-amd64.deb "$pool/libi/libice/libice6_1.0.10-1_amd64.deb" \
    452796e565c9d42386bd59990000ae9c37d85e142e00ee2b14df0787e2bbf970
fetch libice6-arm64.deb "$pool/libi/libice/libice6_1.0.10-1_arm64.deb" \
    1067dcf02c2fcc4e227a911a4b8916f8295a0ac2bcd20ef3e84e550a97733d60
fetch libsm6-amd64.deb "$pool/libs/libsm/libsm6_1.2.3-1_amd64.deb" \
    22a420890489023346f30fecef14ea900a0788e7bf959ef826aabb83944fccfb
fetch libsm6-arm64.deb "$pool/libs/libsm/libsm6_1.2.3-1_arm64.deb" \
    4871361a83b7952eed12e9516e5b5475c8ffc1e6e2d12842373c82f291e82178

install -m 755 scripts/linux/launcher.sh "$common/bundleferry"
install -m 644 scripts/linux/install.sh scripts/linux/fonts.conf README.md src/BundleFerry.Linux/bundleferry.png "$common/"
cp -R docs "$common/"
cp "$cache/NotoSansCJKsc-Regular.otf" "$common/fonts/"
cp "$cache"/{Avalonia-LICENSE,MicroCom-LICENSE,DBus-LICENSE,OFL}.txt "$licenses/"
cp "$cache"/{git-2.56.1,zlib-1.4}.tar.xz scripts/linux/build-git.sh "$licenses/git-source/"
tar -xOf "$cache/git-2.56.1.tar.xz" git-2.56.1/COPYING > "$licenses/Git-COPYING.txt"
tar -xOf "$cache/zlib-1.4.tar.xz" zlib-1.4/LICENSE > "$licenses/zlib-LICENSE.txt"

publish() {
    local rid=$1 arch=$2 deb=$3
    local dest="$tmp/$rid"
    dotnet publish src/BundleFerry.Linux -c Release -r "$rid" --self-contained true \
        -p:RuntimeFrameworkVersion="$runtime" -p:DebugType=None -p:DebugSymbols=false -o "$dest"
    bash scripts/linux/build-git.sh "$arch" "$cache" "$dest/git"
    for lib in libice6 libsm6; do
        dpkg-deb -x "$cache/$lib-$deb.deb" "$tmp/libs"
        cp "$tmp/libs/usr/share/doc/$lib/copyright" "$licenses/$lib-copyright.txt"
    done
    cp -L "$tmp/libs/usr/lib/$arch-linux-gnu"/lib{ICE,SM}.so.6 "$dest/"
}
publish linux-x64 x86_64 amd64
publish linux-arm64 aarch64 arm64

packages=$(dotnet msbuild src/BundleFerry.Linux/BundleFerry.Linux.csproj -getProperty:NuGetPackageRoot)
cp "$packages/microsoft.netcore.app.runtime.linux-x64/$runtime"/{LICENSE,THIRD-PARTY-NOTICES}.TXT "$licenses/"
for name in skiasharp.nativeassets.linux/3.119.4 harfbuzzsharp.nativeassets.linux/8.3.1.3; do
    mkdir "$licenses/${name%%.*}"
    cp "$packages/$name"/{LICENSE,THIRD-PARTY-NOTICES}.txt "$licenses/${name%%.*}/"
done
tar --owner=0 --group=0 -C "$tmp" -czf "$tmp/payload" common linux-x64 linux-arm64
digest=$(sha256sum "$tmp/payload")
sed "s/@PAYLOAD_SHA256@/${digest%% *}/" scripts/linux/install.sh > "$tmp/$label"
cat "$tmp/payload" >> "$tmp/$label"
chmod 755 "$tmp/$label"
mv -f -- "$tmp/$label" "$out/$label"
cd "$out"
sha256sum "$label" | tee "$label.sha256"
