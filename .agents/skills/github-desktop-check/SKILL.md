---
name: github-desktop-check
description: LunaticProject 开发前 Fetch、开发后复查，配合 GitHub Desktop 判断未提交改动是否适合提交，拆分主题并起草中文 Summary 和 Description。用于开始开发、修复、任务收尾或用户要求检查提交时。
---

# GitHub Desktop 提交检查

## 开工前

1. 用 `git rev-parse --show-toplevel` 和 `git branch --show-current` 核对当前工作树与 dev。若不符，指出差异，不替用户切换分支或在错误工作树开发。
2. 有桌面控制能力时按 computer-use 技能连接 GitHub Desktop，核对 Current repository、Current worktree 和 Current branch。匹配后点击 Fetch origin，等刷新结束。若按钮显示 Pull 或 Push，使用 Repository 菜单的 Fetch origin。无法确认窗口或无法使用界面时，在已核实的工作树执行 `git fetch origin`，说明实际渠道。失败时记录原因，标明远端状态未确认，继续本地评估。
3. 记录 HEAD、`git -c core.quotePath=false status -sb -uall`、`git rev-list --left-right --count HEAD...origin/dev`（左为未推送，右为落后）。有领先提交时查看 `git log --oneline origin/dev..HEAD`，单列已提交未推送内容。落后时检查 `git diff --name-only HEAD...origin/dev` 与本地路径交集，提示重叠或分叉。缺少远端引用时不要猜测。
4. 查看 `git diff` 和 `git diff --cached`，检查未跟踪文件内容、资源及配套 .meta。记住已有改动的文件和差异片段，按下述规则给出开工判断。不要把已有修改算作本轮成果。

5. 按仓库授权，远端 dev 有新提交时先同步再开发。先保护本地差异及暂存状态，能快进时拉取或直接快进到刚 Fetch 的 origin/dev。恢复本地修改并解决冲突，核对双方内容、资源引用、未合并路径与同步计数。分叉需要额外提交或改写历史、冲突语义无法判断时，保留双方内容并请用户决定。无更新时不重复轮询。

## 何时建议提交

- 无改动就报告工作区干净。仅有未推送提交时不重复起草。
- 一个独立、可解释、可回退且必要文件齐全的修复就值得提交。文件数和行数只提示复查规模。未完成、冲突、缺依赖或已知验证失败的部分暂缓，写明缺口。排除临时文件、凭据、日志和无关格式变化。
- 多个独立目的建议拆分，每组列出范围和依赖。共享文件具体到片段，无法安全拆开的依赖一起提交。无法确认的二进制变更标为待核实。

## 收尾和草稿

开发结束后合并执行一次第 3、4 步，对比开工基线、期间新增提交和同文件变化，分别说明原有、本轮、归属不明的部分。仅在有新推送迹象时再次 Fetch。没有基线时明确说明。检查拟提交范围的 diff --check（含暂存区），列出实际验证和遗漏。

每次检查都简报分支同步情况和建议（提交、拆分、暂缓或无需提交）。每个可提交组提供可直接复制的中文草稿。

- Summary 用一句动宾短语概括具体结果，优先控制在 50 字内。
- Description 用 2–4 行说明改动目的、关键行为及实际验证范围。不要从文件名推断功能或宣称未做的测试通过。

默认在对话中给出草稿。用户要求填入时，核对 Changes 勾选范围与单组草稿一致，保留已有文案，空白时填写并回读 Summary、Description。不要改变勾选或替换用户草稿。未获相应授权不执行暂存、Commit、Pull、Push、合并、变基、贮藏或丢弃修改。提交建议本身不阻塞后续开发。
