# 符文藏馆 · RuneterraVault

[![Version](https://img.shields.io/badge/version-1.0.0-0AC8B9)](https://github.com/liveldy/RuneterraVault/releases)
[![License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

**符文藏馆（RuneterraVault）** 是一款面向《英雄联盟》与《云顶之弈》的全平台开源跨端套件，集成了全服英雄梯度、海克斯大乱斗数据库、全球总决赛 / MSI 赛事档案、官方 CG 影院、S19 棱彩音乐盛典多轨调音器、联盟语录集锦与桌面交互功能。

- **在线网页端**：`/`（自适应桌面与移动端）
- **官方门户页**：`/portal/`（全端下载与产品介绍）
- **Windows 桌面端**：WPF (.NET 9)，支持本地 WAD 只读资产解析、3D 骨骼渲染、Whisper 语音听译、只读对局实时分析以及小小格温 / 小小阿狸 3D 透明桌宠
- **Android 客户端**：Android WebView 容器 + Holos OAuth2 PKCE 原生深链授权登录
- **服务端**：高性能 Go (`embed` 静态资源 + bbolt 存储 + 缓存代理 + YouTube 官方 CG 按需流式传输)

---

## 核心功能矩阵

| 模块 | 功能摘要 | Windows 桌面端 | Web 网页端 | Android 移动端 |
| :--- | :--- | :---: | :---: | :---: |
| **数据中心** | 全服梯度、英雄百科、出装符文、跨服对比、海克斯大乱斗 | ✅ | ✅ | ✅ |
| **外服战绩查询** | KR / EUW / NA / TW2 / JP1 等 Riot 国际大区实时战绩与隐藏分 | ✅ | ✅ | ✅ |
| **国服实时战绩** | 依托本地腾讯客户端 SGP 只读接口直连查询国服与高分账号 | ✅ | — | — |
| **全球赛事** | 历届 S 赛 / MSI 战绩赛果、荣誉选手、世界赛战队与云顶国际赛 | ✅ | ✅ | ✅ |
| **官方 CG 影院** | 每日同步官方纯 CG 动画元信息与中文标题，支持高画质流式点播 | ✅ | ✅ | ✅ |
| **本地资源工作台** | 只读浏览本地 Game DATA / WAD 资产、3D 皮肤模型、音频提取与听译 | ✅ | — | — |
| **S19 棱彩调音器** | 还原云顶之弈 S19 动态分轨合奏与五声音阶 / 西乐卷帘谱可视化 | ✅ | ✅ | ✅ |
| **联盟语录集锦** | 全英雄官方选人/禁用语音检索，支持 Holos 管理员云端新增与编辑 | ✅ | ✅ | ✅ |
| **对局辅助工具** | 合法只读接入 LCU & 2999 实时端口，5v5 ELO 评分、人机识别与胜率推算 | ✅ | — | — |
| **3D 透明桌宠** | 直接加载 Khada 完整骨骼动画的小小格温、小小阿狸悬浮交互 | ✅ | — | — |

---

## 目录结构

```text
RuneterraVault/
├── desktop/                # .NET 9 WPF 桌面端（模块化壳架构与测试套件）
├── server/                 # Go 后端服务（API、bbolt 存储、嵌入 webapp 与 portalweb）
├── web/                    # React + TypeScript + Vite 响应式网页与移动端前端
├── android/                # Android Kotlin 容器工程（WebViewAssetLoader + PKCE 登录）
├── scripts/                # 发布构建脚本 (build_release.ps1 等)
└── deploy/                 # systemd 服务示例与部署说明
```

---

## 快速构建指南

### 1. 构建网页端

```bash
cd web
npm install
npm run build
```

构建产物可直接复制到 `server/internal/server/webapp/` 与 `android/app/src/main/assets/`。

### 2. 运行服务端测试与构建

```bash
cd server
go test -count=1 ./...
go build -trimpath -o runeterravault-server ./cmd/runeterravault-server
```

### 3. 构建 Windows 桌面端（.NET 9 + Win-x64）

```powershell
dotnet test desktop/RuneterraVault.sln -c Release
dotnet publish desktop/src/RuneterraVault.App/RuneterraVault.App.csproj -c Release -r win-x64 --self-contained true
```

### 4. 构建全平台发布产物（含桌面端安装包、便携包、Android APK 与 Go 服务端）

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build_release.ps1
```

---

## 致谢与合规声明

- 本项目遵循 **MIT License** 开源，仅作为《英雄联盟》社区辅助统计、音画赏析与游戏数据研究工具，严格遵守官方只读接口规范，不包含任何内存修改、注入或自动化操作。
- 模型与素材展示感谢 [CommunityDragon](https://communitydragon.org/)、[Data Dragon](https://developer.riotgames.com/) 与 Khada 模型资源生态支持。
- 统一身份认证基于 **Holos OAuth2 + PKCE**。
