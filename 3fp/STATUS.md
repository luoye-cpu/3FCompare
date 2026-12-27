# 3fp 当前状态

- 最后核对：2026-11-24
- 内核仓：`3fp/kernel`
- 当前分支：`main`
- HEAD：`f09aa37574567178f11216e5d9e8d180bbb39e05`
- 工作区：干净
- 远端：`upstream/main` 与 `origin/main` 均指向同一提交；上游与 fork 只保留 `main`
- 本地保留分支：`wip/host-path-20261123`（独立本地备份线，不推送，不与 main 合并）

## 当前基线

- 3FP 内核：`main`，与上游及 fork 对齐。
- 3FC 出货内核源：`third_party/fff_project`，与实验内核分离。
- 文档：顶层只保留设计规格、当前特性与源码引用定案；项目树不保存历史归档。
- 样张：`samples/media/` 保留本地样张，不入库。
- 历史资料：项目内与项目外均不保留副本；需要时从 Git 提交检索。
- 旧发布/运行产物：已删除，需要时按源码重建。

## 第一次接手

1. 阅读 [`README.md`](README.md) 的边界与目录规则。
2. 阅读 [`docs/README.md`](docs/README.md) 选择当前特性文档。
3. 执行：

```powershell
git -C 3fp/kernel status --short --branch
git -C 3fp/kernel log --oneline -8 --decorate
git -C 3fp/kernel branch -a --verbose
```

4. 若需要构建，先确认两个目录联接存在：
   - `3fp/LakeUI` → `third_party/LakeUI`
   - `3fp/kernel/third_party` → `third_party/fff_project/third_party`

## 仍未闭环的事项

- 3FP 审计修复报告列出的边界项仍需按需处理：GainMap toggle 超时阻塞路径未实机构造、ICTCP 仅诚实降级、普通多图 MPO 未专项回归、RAW synthetic context 所有权未重构。
- 旧发布 tag 与 CK 资产未在本轮变更；任何远端标签、Release 或历史改写都必须单独取得用户批准。
- `wip/host-path-20261123` 是本地备份线，不是待合并分支。是否需要移植其中内容，需逐项审查，禁止直接 rebase 或强推。

## 红线

- 不改 `third_party/fff_project/`；实验只落 `3fp/kernel/`。
- 图片模式只加不改，视频路径保持零行为变化。
- commit / push / tag 必须明确批准；禁止 `git stash`、`reset --hard` 和批量切换工作树。
- 测试产物不落项目根；临时输出使用 `testmedia/tmp/` 或项目外临时目录。
- 结论分级 E1（实机）/ E2（代码可核验）/ U（未知）；“变绿”不等于断言有牙。
