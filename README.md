# 符文藏馆 RuneterraVault

模块化桌面端游戏资源解包与语音转文字工作台（当前版本 `1.0.0` 搭载英雄联盟资源提取模块，支持通过 `IVaultModule` 扩展后续模块）。

## 核心架构

- **Windows 桌面客户端 (`desktop/`)**: 基于 `.NET 9 WPF` + `HandyControl` 构建 Obsidian Dark / Porcelain Light 双主题界面（右上角图标一键切换与个人中心弹窗，全界面可拖拽分栏）。
  - `RuneterraVault.Core`: 只读扫描 `Game\DATA` 与 `LeagueClient\Plugins` WAD 归档、Zstd 解压、现代 Patch 16.21 `PropertyBin` 与多子网格材质解析、`.tex` -> `PNG` 转换、`.skn/.skl/.anm` 骨骼动画驱动与 `.glb/.obj` 导出、客户端装备/符文/召唤师技能/守卫/云顶百科索引、Wwise BNK/WPK HIRC 语音事件精确关联，以及 `SYSTRAN/faster-whisper` 转文字工作进程与跟随 Holos 账号的语音备注同步。
  - `RuneterraVault.Modules.Lol`: 英雄目录（3D 骨骼动画预览与专业调试面板、多子网格贴图切换、Ritobin）、语音映射与转文字工作台（含可编辑备注列）、Plugins 多源资料百科、WAD 浏览器、批量导出与云预设管理。
  - `RuneterraVault.App`: 模块化宿主机、版本检查、主题切换与 Holos OAuth2 PKCE 登录集成。
- **Go 服务端与门户 (`server/`)**: 高并发 Go 服务端（监听 `:4015`，HTTPS 域名 `runeterravault.lmliheng.work`），提供 `/api/health`、`/api/v1/version`、`/api/v1/modules`、CommunityDragon 哈希镜像代理、bbolt 台词与预设云同步、Holos SSO 反向管控接口，以及 `/` 与 `/portal` 产品门户页。

## 本地开发与构建

```powershell
# 运行单元测试（测试隔离读取复制样本，不修改原始游戏数据）
dotnet test desktop\RuneterraVault.sln
cd server && go test -v ./...

# 生成 Windows 1.0.0 安装包、便携包、Linux/Windows 服务端与 manifest.json
powershell -ExecutionPolicy Bypass -File scripts\build_release.ps1
```
