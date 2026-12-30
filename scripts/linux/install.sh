#!/usr/bin/env bash
# package-linux.sh appends a gzipped tar archive to this script.
set -euo pipefail

fail() { echo "BundleFerry 安装提示：$*" >&2; exit 1; }
[[ ${HOME:-} == /* && $HOME != / ]] || fail '请在有个人主目录的用户下运行。'
prefix=${BUNDLEFERRY_PREFIX:-"$HOME/.local"}
[[ $prefix == /* && $prefix != / ]] || fail '安装路径必须为绝对路径。'
parent="$prefix/opt"
app="$parent/bundleferry"
bin="$prefix/bin/bundleferry"
data=${XDG_DATA_HOME:-"$prefix/share"}
if [[ $data != /* || -n ${BUNDLEFERRY_PREFIX:-} ]]; then data="$prefix/share"; fi
menu="$data/applications/bundleferry.desktop"
marker="X-BundleFerry-Installer=user-v1"

owned_app() {
    [[ ! -L $app && -d $app && -f $app/.bundleferry-install ]] &&
        grep -Fxq "$marker" "$app/.bundleferry-install"
}
owned_link() { [[ -L $bin && $(readlink -- "$bin") == "$app/bundleferry" ]]; }
owned_menu() { [[ -f $menu && ! -L $menu ]] && grep -Fxq "$marker" "$menu"; }

case ${1:-} in
    --uninstall)
        owned_app || fail '未找到由安装程序创建的 BundleFerry 目录。'
        if owned_link; then rm -- "$bin"; fi
        if owned_menu; then rm -- "$menu"; fi
        rm -rf -- "$app"
        echo '已卸载 BundleFerry。仓库、同步包及本机同步记录已保留。'
        exit 0 ;;
    --help|-h)
        echo '用法  bash BundleFerry-linux-offline.run [--check | --uninstall]'
        echo '默认安装到当前用户。--check 仅检查兼容性，--uninstall 卸载。'
        exit 0 ;;
    ''|--check) ;;
    *) fail '参数无效。请使用 --help 查看用法。' ;;
esac

case $(uname -m) in
    x86_64|amd64) rid=linux-x64 ;;
    aarch64|arm64) rid=linux-arm64 ;;
    *) fail "当前处理器 $(uname -m) 不受支持。需要 x86_64 或 ARM64。" ;;
esac
libc=$(getconf GNU_LIBC_VERSION 2>/dev/null || true)
if [[ ! $libc =~ ^glibc\ ([0-9]+)\.([0-9]+) ]] ||
   (( BASH_REMATCH[1] < 2 || (BASH_REMATCH[1] == 2 && BASH_REMATCH[2] < 28) )); then
    fail "需要 glibc 2.28 或更高版本。当前为 ${libc:-未知}。"
fi

echo "正在校验 $rid 离线安装包…"
offset=$(LC_ALL=C awk '{ n += length($0) + 1 } /^__BUNDLEFERRY_ARCHIVE__$/ { print n+1; exit }' "$0")
[[ -n $offset ]] || fail '请运行已打包的 .run 文件。'
digest=$(tail -c "+$offset" -- "$0" | sha256sum)
[[ ${digest%% *} == '@PAYLOAD_SHA256@' ]] || fail '安装包不完整，请重新复制 .run 文件。'

if [[ ${1:-} != --check ]]; then
    if [[ -e $app || -L $app ]]; then owned_app || fail "已有其他目录 $app，已停止安装。"; fi
    if [[ -e $bin || -L $bin ]]; then owned_link || fail "已有其他命令 $bin，已停止安装。"; fi
    if [[ -e $menu || -L $menu ]]; then owned_menu || fail "已有其他菜单文件 $menu，已停止安装。"; fi
fi
mkdir -p -- "$parent"
tmp=$(mktemp -d -- "$parent/.bundleferry.XXXXXXXX")
stage="$tmp/new"
installed=no
menu_tmp=
# Called by the EXIT trap, including on an interrupted upgrade.
# shellcheck disable=SC2317
cleanup() {
    if [[ $installed == no && -n $menu_tmp ]]; then
        rm -f -- "$menu_tmp"
        if [[ ! -e $stage ]] && owned_app; then mv -T -- "$app" "$stage"; fi
        if [[ -d $tmp/old ]]; then
            mv -T -- "$tmp/old" "$app"
        elif [[ ! -e $app ]] && owned_link; then
            rm -- "$bin"
        fi
    fi
    rm -rf -- "$tmp"
}
trap cleanup EXIT
mkdir -- "$stage"
tail -c "+$offset" -- "$0" | tar -xzf - -C "$stage" --strip-components=1 common "$rid"
"$stage/bundleferry" --check || fail '运行环境检查失败，请查看上方信息及 README.md 中的 Linux 系统要求。'
if [[ ${1:-} == --check ]]; then
    echo '运行库检查通过。打开界面还需要 X11 或 XWayland 图形桌面。'
    exit 0
fi

mkdir -p -- "$(dirname "$bin")" "$(dirname "$menu")"
echo "$marker" > "$stage/.bundleferry-install"
# Exec uses desktop-entry quoting rules. Percent signs introduce field codes.
command_path=$(printf '%s' "$app/bundleferry" | sed 's/["$`\\]/\\&/g; s/\\/\\\\/g; s/%/%%/g')
icon_path=$(printf '%s' "$app/bundleferry.png" | sed 's/\\/\\\\/g')
cat > "$tmp/menu" <<EOF
[Desktop Entry]
Type=Application
Name=BundleFerry
Name[zh_CN]=BundleFerry 离线代码同步
Comment=使用 U 盘双向传递 Git 提交
Exec="$command_path" %f
Icon=$icon_path
Terminal=false
Categories=Development;RevisionControl;
StartupNotify=false
$marker
EOF
menu_tmp=$(mktemp -- "$data/applications/.bundleferry.XXXXXXXX")
install -m 644 -- "$tmp/menu" "$menu_tmp"
if owned_app; then mv -T -- "$app" "$tmp/old"; fi
mv -T -- "$stage" "$app"
if ! owned_link; then ln -s -- "$app/bundleferry" "$bin"; fi
mv -T -- "$menu_tmp" "$menu"
installed=yes
echo '安装完成。可在应用菜单搜索 BundleFerry，或运行下面的命令。'
printf '%q\n' "$bin"
exit 0
# shellcheck disable=SC2317
__BUNDLEFERRY_ARCHIVE__
