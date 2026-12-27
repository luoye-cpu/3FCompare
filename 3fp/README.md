# 3fp — 3FP「图片模式」独立工作区

> 上游项目：[`Lake1059/FFF_Project`](https://github.com/Lake1059/FFF_Project)。本目录承载 3FP 图片模式、上游 PR 与 3FC 之间的独立实验，不替代根仓构建依赖。

## 目录结构

```text
3fp/
├─ README.md                  # 本文件：边界、结构与硬规则
├─ STATUS.md                  # 当前快照与下一步
├─ docs/
│  ├─ README.md               # 活跃文档索引
│  ├─ 00～03                  # 设计规格、可行性、实现规划、上游策略
│  └─ 1xx                     # 当前特性与源码引用的技术定案
├─ kernel/                    # 独立 git 仓（FFF_Project fork）
├─ samples/
│  ├─ media/                  # 样张字节（不入库）
│  ├─ tools/                  # 样张生成脚本（入库）
│  └─ README.md
├─ tools/                     # 3FP 探针、验证与打包脚本
└─ LakeUI -> ../third_party/LakeUI   # 目录联接
```

`patches/` 不是常驻目录。仅在上游 PR 准备期间临时生成，PR 结束或合并后清理，不在项目根长期堆放，也不再单独生成项目内归档包。

## 边界

1. **实验只落 `3fp/kernel/`。** 不修改 `third_party/fff_project/`；那是 3FC 的出货内核源。
2. **图片模式只加不改。** 视频路径行为必须保持零变化；图片逻辑必须由模式开关门控，关闭时不可达。既有缺陷修复单独成提交并附带回归证据。
3. **大文件不入库。** 样张、构建产物、日志、截图和压缩包不进入根仓；历史文档与构建产物均不保留本地备份，Git 历史是唯一来源。
4. **嵌套仓分开判定。** `3fp/kernel` 是独立 Git 仓；根仓的 `git status` 不代表内核干净，反之亦然。
5. **提交/推送需明确批准。** 禁止 `git stash`、`git reset --hard`、未经确认改写历史。

## 环境准备

```powershell
# 1) 内核工作副本（缺失时）
git clone https://github.com/luoye-cpu/FFF_Project.git 3fp/kernel

# 2) 目录联接
New-Item -ItemType Junction -Path 3fp\LakeUI -Target third_party\LakeUI
New-Item -ItemType Junction -Path 3fp\kernel\third_party -Target third_party\fff_project\third_party

# 3) 确认分支与同步状态
git -C 3fp/kernel status --short --branch
git -C 3fp/kernel log --oneline -1
```

`3fp/LakeUI` 与 `3fp/kernel/third_party` 指向主仓第三方依赖。清理 `third_party/` 后必须重建联接。

## 构建与验证

```powershell
# 内核工程
MSBuild.exe 3fp\kernel\FFF.Native\FFF.Native.vcxproj /p:Configuration=Release /p:Platform=x64 /m

# 内核对齐检查（示例）
powershell -ExecutionPolicy Bypass -File 3fp\tools\check_upstream_docs.ps1
```

运行所需 Shared FFmpeg DLL 复用根仓 `runtime/`。不要用 `tools/构建全部.ps1` 构建实验内核；该脚本只服务于出货内核与 3FC。

## 文档与当前状态

- 先读 [`STATUS.md`](STATUS.md)。
- 活跃技术文档索引见 [`docs/README.md`](docs/README.md)。
- 项目不保存历史推进记录副本；需要时从 Git 提交检索。
- 上游 PR 流程与旧提案见 [`../docs/upstream`](../docs/upstream)。

## 回流方向

| 目标 | 路径 |
|---|---|
| 上游 3FP | 在 `3fp/kernel` 分支验证 → 临时导出补丁/PR 材料 → issue/PR → 归档过程件 |
| 3FC | 上游 PR 合并 → 更新 `tools/构建全部.ps1` 的内核基线 → 重建并走发布门禁 |

顺序始终是：**先在 3FP 定稿，再回流 3FC**；不得在 3FC 侧另起第二份实现。
