# WingetStore

基于 Windows App SDK（WinUI 3）的 winget 图形化应用商店。搜索、安装、升级、卸载全部走本机 winget，
不引入第三方包管理器，也不缓存任何安装包。

## 功能概览

- **首页**：按分类展示 curated.json 中的推荐应用，骨架屏加载，失败可重试。
- **搜索**：300 毫秒防抖，按源筛选，显示已安装/队列中状态。
- **已安装**：本地筛选与排序、导出清单、卸载与单项升级。
- **更新**：列出可升级项，支持单项升级与全部升级入队。
- **详情**：版本选择、安装范围、静默/强制开关、winget show 原文。
- **源管理**：查看、添加、刷新、删除 winget 源。
- **设置**：主题、默认安装范围、静默安装、安装前确认、最大并发（1–30）、运维工具。
- **任务队列**：右侧 360px 抽屉，实时进度、并发调度（最多 30）、任务置顶、一键暂停/继续、取消、失败重试、清空已完成。
- **应用图标**：已安装包从注册表 `DisplayIcon` 本地提取，未安装包向 winget.run 查询 `IconUrl`，超时或缺失时回落首字母色块。
- **简介翻译**：详情页可将英文简介一键译为中文，结果按包缓存到本地，可随时切回原文。

## 环境要求

| 项目 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 1809（17763）及以上，推荐 Windows 11 |
| SDK | .NET 8 SDK |
| IDE | Visual Studio 2022 17.10+，勾选“.NET 桌面开发”与“Windows 应用开发”工作负载 |
| 运行时 | Windows App Runtime 1.7（首次 F5 时由 Visual Studio 自动部署） |
| winget | 需已安装“应用安装程序”（App Installer），`winget --version` 可正常输出 |

## 构建与运行

1. 生成 MSIX 图标资源（只跑一次，可重复执行覆盖）：

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\GenerateAssets.ps1
   ```

2. 用 Visual Studio 2022 打开 `WingetStore.sln`。
3. 等待 NuGet 还原完成（首次会下载 Windows App SDK 与 ComInterop 投影）。
4. 平台选择 `x64`（ARM 设备选 `ARM64`），按 F5 部署并启动。
   首次部署时 Visual Studio 会提示创建自签名证书，按向导完成即可。

命令行编译（不打包，适合 CI 校验）：

```powershell
dotnet build .\src\WingetStore\WingetStore.csproj -p:Platform=x64 -c Debug
```

## 架构：COM + CLI 混合路线

| 能力 | 实现 | 说明 |
| --- | --- | --- |
| 搜索 | COM `PackageCatalog.FindPackagesAsync` | 名称包含匹配，失败自动降级 CLI `search` |
| 已安装列表 | COM `LocalPackageCatalog.InstalledPackages` | 仅取 Id/Name/Publisher/Description |
| 已安装版本与来源 | CLI `list` | COM 不提供版本号，故用 CLI 补充 |
| 详情/版本 | CLI `show`、`show --versions` | 5 分钟内存缓存 |
| 安装/升级/卸载 | CLI `install` / `upgrade` / `uninstall` | 带 `--exact` 与两个 `--accept-*` |
| 源管理 | CLI `source list/add/remove/update` | 表格解析，按 2 个以上空格切列 |
| 导入导出 | CLI `import` / `export` | 文件选择器选路径 |

COM 调用全部集中在 `WingetCatalogService`，用 `SemaphoreSlim(1,1)` 串行化。
任何 COM 异常都会写日志、切换到 CLI 兼容模式，并在界面顶部显示“已切换兼容模式”。

### 关于 `list` 命令

规格中的命令表未列出 `winget list`，但“版本号一律不从 COM 取”与“已安装页展示版本/来源”
两条约束只能由 `list` 同时满足，因此 `IWingetCliService.ListInstalledAsync` 使用
`list --disable-interactivity` 解析表格补齐版本与来源，其余命令严格按命令表执行。

### 关于 `show` 的 `--source`

`show` 不指定源时 winget 会遍历全部源。若某个源（典型是 msstore）的协议尚未接受，
命令会直接以“未同意一个或多个源协议”取消，详情页因此空白。所以详情与版本查询固定追加
`--source`（默认 `winget`，与安装命令保持一致），用单源查询规避协议阻塞。
这是对本机 winget 1.29 实际行为的必要适配，不改变 `--id` + `--exact` 的精确匹配语义。

## CLI 命令与退出码

所有命令自动追加 `--disable-interactivity`（`--version` 除外），安装/升级/导入追加
`--accept-package-agreements --accept-source-agreements`。

退出码为 HRESULT 形式，非 0 时界面显示 stderr 原文并提供“复制日志”。常见值：

| 退出码 | 含义 |
| --- | --- |
| `0x00000000` | 成功 |
| `0x8A150001` | winget 内部错误 |
| `0x8A150002` | 命令行参数无效 |
| `0x8A150014` | 该包已安装 |
| `0x8A15002B` | 未找到匹配的包 |

完整码表以 winget 官方仓库 `doc/` 与 `AppInstallerErrors.h` 为准；本应用不对退出码做中文猜测，
只透传 CLI 的原始输出。

## 目录结构

```
WingetStore.sln
src/WingetStore/
  App.xaml(.cs)                 应用入口与 DI 装配
  MainWindow.xaml(.cs)          外壳：标题栏、导航、队列抽屉
  Models/                       领域模型
  Services/                     接口与实现（日志/COM/CLI/聚合/队列/设置/通知/对话框/导航）
  ViewModels/                   9 个视图模型
  Controls/PackageCard.xaml     推荐卡片
  Views/                        7 个页面
  Helpers/                      表格解析与 XAML 转换器
  Assets/curated.json           推荐数据
tools/GenerateAssets.ps1        图标生成脚本
```

## 数据与日志

- 设置：`%LOCALAPPDATA%\WingetStore\settings.json`
- 日志：`%LOCALAPPDATA%\WingetStore\logs\app-yyyyMMdd.log`，保留 7 天

MSIX 打包运行时，Windows 可能对上述路径做包级重定向，实际文件位于
`%LOCALAPPDATA%\Packages\WingetStore_*\LocalCache\Local\WingetStore`。
“设置 → 运维 → 打开日志目录”打开的是应用视角下的路径。

## 已知限制

- COM 目录不返回版本号，搜索结果卡片不显示版本；详情页版本由 `winget show` 提供。
- 表格解析按“连续两个及以上空格”切列，列内容本身含多空格时可能错位。
- 行尾 `…` 表示 CLI 已截断，应用保留可见文本，不推断被截断部分。
- 源下拉在 COM 模式下只影响兜底 CLI 搜索；COM 仅索引 winget 源。
- 卸载使用 `--silent`，部分安装器仍可能弹出自身界面。
- 需要管理员权限的机器级安装由 winget 自行申请提权，应用不主动提升。

## 许可

本项目采用 [MIT 许可证](LICENSE)，Copyright (c) 2026 tianqi-studio。

第三方组件遵循各自许可：winget（Microsoft，MIT）、Windows App SDK（Microsoft，MIT）、
CommunityToolkit.Mvvm（.NET Foundation，MIT）。

winget 及其清单数据的版权归 Microsoft 与各包发布者所有；“winget”为 Microsoft 的商标，
本项目与其无隶属或背书关系。
