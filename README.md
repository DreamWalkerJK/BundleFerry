# BundleFerry

在 Windows 和 Linux 桌面之间用 U 盘双向传递 Git 提交。两端可以使用不同系统，也可以都用 Linux。收到同步包后先预览，再决定是否合并。日常同步不依赖网络、远程仓库或 GitHub 账号。

![BundleFerry 中文主界面](docs/start.png)

## Linux 桌面离线安装

把 `BundleFerry-linux-offline.run` 和同名的 `.run.sha256` 文件一起复制到内网。在这两个文件所在的目录打开终端，以日常使用的普通用户执行以下命令。请从可信来源取得安装包和校验文件。安装过程不联网，无需 sudo、系统 Git 或 .NET SDK。

```bash
sha256sum -c BundleFerry-linux-offline.run.sha256 &&
bash ./BundleFerry-linux-offline.run
```

安装器自动识别 **x86_64 和 ARM64（aarch64）**，只解压本机所需的版本。安装完成后，在应用菜单搜索 **BundleFerry**，或者运行 `~/.local/bin/bundleferry`。可以拔出安装用的 U 盘。程序安装在 `~/.local/opt/bundleferry`，请把项目仓库和同步包保存在这个目录之外。

- 适用于 glibc 2.28 及以上的 64 位 Linux 图形桌面，使用 X11 或启用 XWayland 的 Wayland。仅有终端的服务器、Alpine 的 musl 环境和其他 CPU 架构不适用。预留约 300 MiB 本地空间用于安装和升级，另需同步包和仓库空间。
- 不确定系统是否兼容时，先运行 `bash ./BundleFerry-linux-offline.run --check`。该命令在临时目录检查运行库和 Git，实际打开窗口需要可用的图形会话。安装后可运行 `~/.local/bin/bundleferry --check`。
- 包内含 .NET 10、Git 2.56.1、中文字体和部分 X11 组件。精简系统仍需系统自带的 glibc、libstdc++、ICU、OpenSSL、Fontconfig、常用 X11 客户端库及其依赖（如 libbsd 和 libuuid）。若检查提示缺库，请使用对应发行版和架构的离线介质补齐。文件选择器可使用桌面门户或 GTK 3，也可直接输入完整路径。使用内置 Git 不会修改系统 Git。
- 关闭程序后重新执行安装命令即可升级。运行 `~/.local/bin/bundleferry --uninstall` 卸载，保留程序目录之外的仓库、同步包及本机同步记录。

![Linux 桌面上的 BundleFerry](docs/linux.png)

## Windows 离线安装

将 `BundleFerry-win-x64-offline.zip` 解压到本地目录。保留同级的 `MinGit` 文件夹，双击 `BundleFerry.exe`。离线版包含 .NET 10 和 MinGit，适用于 Windows 10/11 x64。

## 第一次把代码带到内网

1. 按两台电脑各自的系统安装 BundleFerry。两端共用相同的 Git bundle 和校验文件格式。
2. 在外网仓库提交要传递的修改。打开「导出同步包」，拖入仓库根目录，选择分支和「完整包」，将保存位置设为 U 盘。也可以先导出到本地，再复制两个文件。
3. 将生成的 `.bundle` 和同名 `.bundle.sha256` 一起带到内网。在内网把 `.bundle` 拖入程序，选择空文件夹，点「预览同步包」。核对分支、提交和校验结果后，点「创建本地仓库」。
4. 内网已有同一项目时，直接选已有仓库根目录。若该目录只有复制来的源码、没有 Git 历史，请选一个新的空文件夹还原，再用 IDE 比较并迁移本地修改。

## 内网改完再带回外网

1. 在内网正常提交。打开「导出同步包」，选同一仓库和分支。工具会根据上次收到的提交自动选中「增量包」，也可以手动填写对端已拥有的提交 ID。
2. 将两个文件带回外网，选「导入同步包」和原有仓库，预览后确认。以后两个方向的操作相同。
3. 自动基点按仓库和分支保存。只有收到并确认导入后才更新对端进度。漏掉一次传递时，重新导出仍会携带尚未确认的提交。只单向发送时可能重复携带旧提交，可手动指定对端确认过的基点减少体积。若无法确认基点，选完整包。

| 预览结果 | 确认后发生什么 |
| --- | --- |
| 可以直接快进 | 更新当前分支，保留原有提交记录 |
| 双方都有新提交 | 预检通过后创建一个合并提交，保留两端历史 |
| 检测到合并冲突 | 把对端版本保存为 `ferry/incoming-…` 分支，当前工作区保持原样。回到 IDE，把这个分支合入目标分支，逐个解决冲突并提交 |
| 已包含全部提交 | 仅记录对端进度。旧包不会回退当前分支 |
| 新分支 | 在同一项目中创建包内分支，保留当前检出分支 |
| 未提交、正在合并或分支不匹配 | 按提示处理后重新预览。目标已有同名分支时请先切换到该分支 |

完整包包含所选分支可达的全部已提交历史，可能包括曾被删除的文件。每个包传一个本地分支，其他分支可分别导出。未提交内容、独立标签、未合并的其他分支、Git LFS 实体和子模块仓库需另行处理。请按单位规定选择允许交换的代码和介质。

## 校验与恢复

- SHA-256 能检查复制错误。请从可信来源接收同步包，校验文件不提供签名或加密。兼容只含一个分支的原生 Git bundle，没有配套校验文件时界面会提示。
- 预览用临时 Git 对象库比较双方提交，列出最近 30 条记录并检查冲突。大仓库需要在系统临时目录留出解包空间。确认导入后会重新核对包内容、当前分支、提交和工作区。
- 每次快进或合并前，工具在 `refs/bundleferry/previous/<分支名>` 保存更新前的提交。以 main 为例，执行 `git branch before-sync refs/bundleferry/previous/main` 即可创建查看原版本的分支。下一次同步会更新这个恢复点。
- 「同步记录」包含本机最近 100 次成功操作的时间、路径、分支和提交 ID，Windows 上保存在 `%LOCALAPPDATA%\BundleFerry\history.txt`，Linux 上默认保存在 `~/.local/share/BundleFerry/history.txt`，也遵循 `XDG_DATA_HOME`。增量基点保存在各仓库的 `refs/bundleferry/peer/<分支名>`。首次还原的仓库不会把 U 盘设为远程地址。
- 接收方缺少增量基点时，请先导入前序包或向发送端索取完整包。两个仓库没有共同历史时，请选对仓库或使用新的空文件夹。浅克隆需要先补齐历史。
- 双方均有提交时，生成合并提交需要配置 Git 的 `user.name` 和 `user.email`。自定义合并驱动、仓库钩子及筛选器可能影响实际结果。若 Git 报告合并未完成，请在 IDE 中处理，或在确认要放弃这次合并后执行 `git merge --abort`。

## 构建与验证

两端开发均使用 .NET 10 SDK 和 Git 2.39+。下列构建命令供开发者使用，安装成品无需构建。

### Linux

```bash
dotnet build src/BundleFerry.Linux -c Release
dotnet test tests/BundleFerry.Tests -c Release
dotnet run --project tests/BundleFerry.Linux.Smoke -c Release
dotnet run --project src/BundleFerry.Linux
bash scripts/package-linux.sh
```

图形测试使用真实的 Avalonia 窗口和临时仓库，验证完整包、重新预览、增量回传和快进，截图写入 `artifacts/linux-smoke`。无显示器的构建机可用 `xvfb-run -a` 运行测试。源码运行时需备好中文字体和桌面库，包括 libICE 和 libSM。

在联网的 Linux 机器上打包需要 Bash、GNU make、GNU tar、gzip、xz、curl、dpkg-deb、Zig 0.15.2 和 .NET 10 SDK。脚本校验下载文件后，为两个架构分别发布程序并编译内置 Git，在 `artifacts` 下生成 `.run` 和 `.run.sha256`。组件许可、Git 与 zlib 源码和构建脚本随包放在 `licenses` 目录。运行 `bash scripts/linux/test-install.sh artifacts/BundleFerry-linux-offline.run` 可在临时目录验证安装和卸载。

### Windows

打包脚本使用 PowerShell 7。

```powershell
dotnet build BundleFerry.slnx -c Release
dotnet test tests/BundleFerry.Tests -c Release
dotnet run --project tests/BundleFerry.Smoke -c Release
dotnet run --project src/BundleFerry.Desktop
pwsh -File scripts/package.ps1 -WithMinGit
```

集成测试创建临时仓库验证真实的 Git 往返。桌面测试使用 WPF 控件完成全量和增量传递，界面截图保存在 `artifacts/smoke`。打包结果在 `artifacts` 下。省略 `-WithMinGit` 可生成使用本机 Git 的版本。

离线版使用 [Git for Windows 提供的 MinGit](https://github.com/git-for-windows/git/releases/tag/v2.56.1.windows.2)，脚本在解压前校验官方发布的 SHA-256。Git 通过独立进程调用，许可及组件声明随 MinGit 分发。.NET 运行时的许可和第三方声明在压缩包根目录。
