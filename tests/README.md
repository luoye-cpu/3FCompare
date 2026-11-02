# tests/ —— 测试统一目录

本目录收纳所有测试工程，与 `src/`（产品代码）分离：

| 工程 | 类型 | 用途 |
|---|---|---|
| `3FCompare.Core.Tests` | 单元测试（xunit） | FrameTimeline 帧/秒步进换算、SyncController 多会话同步（含漂移校正）、GridLayout 网格布局、**GridPartition 合并态几何（权重→格表、拖动只改相邻两列、5% 下界、末边界逐位贴边、朝向候选含 1×2）**、ToneMapping 色调映射参数、设置/会话 JSON 序列化、**PixelReadback 片源↔后台缓冲坐标域换算**、**RenderStallWatchdog 呈现停滞判定**、**EngineDto 契约** |
| `3FCompare.Platform.Tests` | 平台层单元测试（xunit） | ViewPan 缩放/平移与光标锚点、MagnifierPlacement 放大镜定位、PlaybackCoordinator 配额、FrameCapture 抓帧路由、CrashGuard 崩溃守卫、LanguageManager 中英键覆盖、ProbePoint 哨兵 |
| `3FCompare.SmokeTests` | 控制台冒烟 | E3 可达性冒烟：**始终走演示引擎**（合成画面，无需真实 DLL）全流程（打开 → 步进 → 循环 → 一致性） |

> 用例数**不在本文档写死**：它会随每次提交漂移，写死必然过期（本文档曾长期写「175 例」，
> 实际早已翻倍）。跑完看 `dotnet test` 自己的汇总即可。

## 目录布局（2026-10-22 规范化，`testmedia/` 已并入本目录并删除）

| 位置 | 放什么 | 入库 |
|---|---|---|
| `3FCompare.Core.Tests/` `3FCompare.Platform.Tests/` `3FCompare.SmokeTests/` | xunit 工程与控制台冒烟 | 是 |
| `media/video/real/` | 真实片源（Jellyfin 官方测试库），带 `SOURCES.md` 溯源与下载命令 | 否 |
| `media/video/synthetic/` | ffmpeg `testsrc` 合成图案（`small/test/vidA/vidB/test_4k_*`/`test_8k_*`）——**只用于坐标/映射类断言，实机画质判据禁止用它** | 否 |
| `media/video/derived/` | 由 real 派生的帧率夹具（24fps / 240fps） | 否 |
| `media/video/hdr10plus/` | HDR10+ 注入三臂（nocurve / preserve / rolloff） | 否 |
| `media/elementary/hdrmeta/` | 裸 HEVC  elementary 流（Vivid / PQ 边数据探针）+ 探针脚本 | 否 |
| `media/danmaku/` | 弹幕 xml 夹具 | 否 |
| `harness/` | 驱动脚本（UI 驱动、场景编排），按被测域建子目录 | **是** |
| `tools/` | 小探针工程（`enumtest`、`renderbench`） | **是** |
| `output/` | 验收 harness 的**产物**：日志 / 截图 / A-B 臂快照 / `tmp/` 一次性临时件 | 否 |
| `experiments/` | 一次性实验，永不进上游 | 否 |

**新验证轮次的落盘规矩**：驱动脚本进 `harness/<被测域>/`（入库），产物进 `output/<实验名>-<YYYYMMDD>/`
（不入库）。`output/` 这个**路径名不能改**——台账按它点名复现命令：跟踪文件里 **179 行 / 24 个文件**
（`git grep -c -F tests/output -- docs CHANGELOG.md 3fp/docs`），把被 `.gitignore` 拦住的私有台账
也算上是 **260 行 / 33 个文件**（`grep -r --include='*.md'` 全 docs）。改名等于一次废掉这两批命令。

### 老路径 → 新路径（旧台账里的命令照此翻译）

| 旧 | 新 |
|---|---|
| `testmedia/media/real/` | `tests/media/video/real/` |
| `testmedia/media/<合成片>.mp4` | `tests/media/video/synthetic/` |
| `testmedia/media/derived_*.mp4` | `tests/media/video/derived/` |
| `testmedia/media/hdr10plus/` | `tests/media/video/hdr10plus/` |
| `testmedia/media/hdrmeta/` | `tests/media/elementary/hdrmeta/` |
| `testmedia/tools/` | `tests/tools/` |
| `testmedia/tmp/` | `tests/output/tmp/` |
| `testmedia/*.ps1` | `tests/harness/ui-drive/` |
| `_3fc_tmp/fixtures/`（容器/像素格式夹具，10-18 VSR 轮） | `tests/media/video/container-fx/` |
| `_3fc_tmp/gen_vsr*.py`、`_3fc_tmp/{dup,scrgb_vsr,truehdr}_round.ps1` | `tests/harness/vsr/` |

> 媒体本体体积大，全部由 `.gitignore` 覆盖；缺夹具时按 `media/video/real/SOURCES.md`
> 与 `docs/09-测试素材与实机验证.zh.md` 的下载命令取回，不要向别人要文件。

## 运行

```powershell
# 全部单元测试（两套，都要跑）
dotnet test tests/3FCompare.Core.Tests
dotnet test tests/3FCompare.Platform.Tests

# E3 冒烟（演示引擎，合成画面，无需真实 DLL）
dotnet run --project tests/3FCompare.SmokeTests -- [--demo] <视频路径...>
```

> `tests/output/` 是验收 harness 的**产出目录**（日志 / 夹具 / 源码树快照），
> **整目录已被 `.gitignore` 忽略**（实测 `git ls-files tests/output` = 0 条），不要把产物往这里提。

> 真实内核（FFF.Native）的验证请走 App 的 `--selftest`：需 Avalonia UI 消息循环
> （2026-08-22 起主程序已由 WinForms 迁移到 **Avalonia 12**，WinForms 版归档于 tag `winforms-final`），
> 控制台冒烟不适用真实模式——检测到真实 DLL 也只会打印提示，仍然实例化 `SimulatedEngine`
> （见 `3FCompare.SmokeTests/Program.cs` 头部注释）。

## 递归删除的唯一硬前置：先扫 reparse

本仓到处是**目录联接**当工作树快捷方式：`3fc-followhand/third_party/fff_project` →
`third_party/fff_project`（正本）、`3fp/kernel/third_party` → `third_party/fff_project/third_party`、
`_3fp-fix/prsplit3/{LakeUI,work/third_party/*}` → `3fp/LakeUI` 与内核依赖正本、
`_3fc_tmp/{LakeUI,pr33-wt/{runtime,third_party}}`、`tests/output/pr-assembly-20261012/*` → 正本。
`Path.rglob`/`du`/`os.walk` 都会**钻进去**，所以在这些块里做递归删除前必须逐目录
`os.lstat(p).st_file_attributes & 0x400` 点名，命中就把该子树整块排除。
2026-10-22 就是漏了这一步，从 `3fc-followhand` 穿透删掉了出货内核树的构建产物
（正本内**被跟踪的源文件 0 损失**，`git -C third_party/fff_project status` 无 ` D`；
内核 DLL 与 183 件 ffmpeg/vcpkg 依赖已按字节同值从根侧孪生副本补回，清单
`_3fc_tmp/migrate-20261022/restore_manifest.json`）。

## 保留判据（2026-10-23 收口）

只有两类东西允许留在仓内：**最新构建 + `publish/PLAN` 的外部支持件**，以及
**任何 git 树都不覆盖的唯一副本**。历史构建、历史快照、自造备份一律不留——
`git diff`/`git log` 能复现的东西，再存一份 patch、bundle、`_quarantine_*` 目录都是无效备份。

本轮据此删掉 30 个 zone（`recovery-*` 18 个、`_quarantine_*` 3 个、`.3fc_dumps`、`3fc-backups`、
`3fc-followhand`、`audit-baseline`、`_3fp-fix/{pr1,prsplit3,review20261009,prredo20261009,laneL1,laneL3,laneN-apply}`、
`tests/output/tp-dv-removal-20261013`、`publish/{build,3FCompare-v0.3.0-beta-x64-full,*.7z}`、`build`、
`3fp/build/FFF.Native*.bak*`）＋ `3fp/build` 过期轮次里的 696 件二进制；同轮 `.txt/.log/.md` 读数留下。

保留的唯一副本已收进 `tests/output/uniqueness-20261022/`（178 MB / 6,475 件 + `manifest.json`）：
git 树里没有的源码 5,774 件、驱动脚本 694 件、`fdk-aac.lib`（`3fp/docs/100:214` 点名）、
libiamf 克隆的 3 件未提交源码 + 其 `git diff` 补丁（24,932 B，代替那 10.5 GB 克隆本体留档）。

根上的 `.3fc_kernel_baseline.bundle` **不是自造备份，是唯一副本**：它 93 个头里有
**88 个 ref 名在本地任何一棵 git 树都不存在**（含出货分支 `3fcompare/hdr10plus`@`d2f5826`、
19 条 `backup/*`、`refs/remotes/fork/*`），删了那些名字就没了 —— 所以它留着。

`3fp/build` 留下的最新构建：顶层 `FFF.Native.dll`（10-22 21:28）、当轮探针 exe、
以及该目录播放器要加载的 FFmpeg dll。
