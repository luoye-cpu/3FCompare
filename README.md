# 3FCompare

Windows 桌面端多路逐帧画质对比工具，播放与解码后端复用 [FFF_Project](https://github.com/Lake1059/FFF_Project) 的 **3FP** 内核。

> 最近结构整理：2026-11-24 · 版本真源：`src/3FCompare/3FCompare.csproj` 的 `<Version>`（当前 `0.3.2-beta`）

## 主要能力

- 1～9 路视频同步播放、逐帧/逐秒步进与网格对比
- 左右拉动揭示、无缝缩放/平移、像素探针与放大镜
- 硬件解码开关、多 GPU 选择、Windows Advanced Color 与 VRR 显示链路
- 会话保存、截图、媒体信息、音频面板、A/B 时间轴标记
- Avalonia 12 + .NET 11，支持 NativeAOT 发布

详细需求、架构和既有技术定案见 [`docs/README.md`](docs/README.md)。

## 仓库结构

```text
3FCompare/
├─ README.md                     # 本文件：唯一项目入口
├─ CHANGELOG.md                  # 发布与变更历史
├─ THIRD-PARTY-NOTICES.md        # 第三方组件与许可
├─ global.json / pack.ps1        # SDK 版本与发布打包
├─ src/                          # 3FCompare 主程序与 Core、解决方案
├─ tests/                        # 单元、平台与冒烟测试代码
├─ tools/                        # 构建、探针、发布门禁与维护脚本
├─ runtime/                      # 运行时 Shared FFmpeg DLL
├─ third_party/                  # 内核依赖、LakeUI、vcpkg 与第三方源码
├─ test/                         # 唯一测试素材入口（assets/index/smoke）
├─ testmedia/                    # 历史测试路径与辅助脚本（只读兼容）
├─ 3fp/                          # 3FP 图片模式/上游 PR 独立工作区
│  ├─ README.md
│  ├─ STATUS.md
│  ├─ docs/                      # 当前设计、特性与源码引用定案
│  ├─ kernel/                    # 独立 git 仓，跟踪 upstream/main
│  ├─ samples/                   # 样张与生成工具
│  └─ tools/                     # 3FP 专用探针与验证脚本
├─ docs/                         # 当前项目文档与上游材料
└─ .workbuddy/memory/MEMORY.md   # 唯一项目记忆索引
```

`release/`、`dist/`、`3FP-runtime/`、`kit/` 等构建/发布/临时产物不再保留在项目树中，旧产物已删除，需要时从源码重建。项目树与项目外均不保存历史文档备份；Git 历史是唯一版本化来源。

## 构建与验证

```powershell
# 还原并构建
dotnet build src/3FCompare.slnx -c Release

# 单元/平台/冒烟测试
dotnet test src/3FCompare.slnx -c Release

# 全量构建（内核基线、DLL 部署与主程序）
powershell -ExecutionPolicy Bypass -File tools/构建全部.ps1

# 发布门禁 / 打包
powershell -ExecutionPolicy Bypass -File tools/发布门禁.ps1
powershell -ExecutionPolicy Bypass -File pack.ps1
```

完整发布流程见 [`docs/PACKAGING_SPEC.md`](docs/PACKAGING_SPEC.md)。测试素材规则见 [`test/README.md`](test/README.md)，提交与 PR 规则见 [`docs/113-提交与PR撰写规范.zh.md`](docs/113-提交与PR撰写规范.zh.md)。

## 3FP 工作区

`3fp/kernel` 是独立的 3FP fork 仓，当前同步 `upstream/main` 与 `origin/main`；`third_party/fff_project/` 是 3FC 的出货内核源，两者互不替代。进入 3FP 前先读 [`3fp/README.md`](3fp/README.md) 和 [`3fp/STATUS.md`](3fp/STATUS.md)。

## 维护原则

1. Git 历史、源码和唯一测试素材不因目录整洁而被删除。
2. 新增测试字节只放 `test/assets/`，并登记 `test/index/` 下四份索引。
3. `bin/`、`obj/`、`TestResults/`、`publish/`、日志和临时截图均视为可重建产物，不长期留在项目内。
4. 项目树与项目外均不保存历史文档副本；需要旧内容从 Git 提交取回，活跃目录只保留当前入口和被源码引用的定案。
5. 提交、推送、打 tag 必须取得用户明确批准；禁止 `git stash`、`git reset --hard` 和大批量切换工作树。

## 许可

本项目包含 FFmpeg、libass、LakeUI、libiamf 等第三方组件。分发前必须完整阅读 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)，并遵守各组件的独立许可。
