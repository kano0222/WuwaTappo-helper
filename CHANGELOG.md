# 更新日志

## [0.3.9] - 2026-12-30

### 宝箱领取

- 修复领取一个宝箱后，另一箱已到期的冷却时间被服务器清零，导致助手误报领取异常、要求人工核对的问题。

### 软件更新

- 公告提供有效的新版安装包信息时，即使 GitHub API 配额已用完，也能下载更新。
- 旧公告不会覆盖已提示的更高版本。新版安装包尚未上传时，可稍后重新检查更新。安装包大小或摘要校验失败后，点击「重试下载」会重新核实安装包信息。

<!-- en
### Chest claims

- Fixed a false warning that asked you to review a successful claim when the server cleared the other chest’s expired cooldown.

### Software updates

- You can download updates even when the GitHub API rate limit is reached if the announcement includes valid package details.
- Older announcements no longer replace a newer version prompt. If the package is not yet available, check again later. After a size or checksum mismatch, retrying the download refreshes the package details.
-->

<!-- release-only -->
### 手动升级

从托盘退出助手后，将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留根目录的 `config.local.json` 和整个 `runtime/` 目录。若有待核对的操作，请保留 `pending.json`，使用原账号启动后台继续核对。
<!-- /release-only -->

## [0.3.8] - 2026-12-30

### 桌宠 1.0.7 适配

- 支持国服和国际服桌宠 1.0.7，修复更新后助手一直显示「正在等待桌宠启动」的问题。同步适配自动补数、快速双箱、宝箱倒计时和自动升阶合成。
- 当前设备未激活时，助手暂停自动操作。请在桌宠中激活当前设备，助手不会自动切换设备。

### 自动领取与异常恢复

- 修复领取后桌宠显示的已消耗次数回退，导致助手一直等待的问题。账号数据长时间未同步时，助手会提示核对。
- 确认异常记录后，助手会跳过仍在冷却的宝箱，另一侧到期仍可领取。
- 确认点击数异常（70003）后，助手会等待 5 分钟再尝试领取。同步有进展时可提前恢复。总览会区分「等待桌宠上报点击数」和「等待桌宠同步已消耗次数」。

<!-- en
### Desktop pet 1.0.7

- Added support for CN and Global 1.0.7 clients. Fixed the helper getting stuck waiting for the pet to start after an update. Updated automatic click replenishment, fast dual claims, chest timers and automatic enhance synthesis.
- Automation pauses when this device is inactive. Activate it in the desktop pet to continue. The helper never switches devices automatically.

### Automatic claims and recovery

- Fixed an indefinite wait when the pet reverted its spent click count after a claim. The helper now prompts you to review persistent sync issues.
- After you acknowledge an issue, the helper skips a chest still on cooldown and can claim the other chest when ready.
- After you acknowledge a click count error (70003), the helper waits five minutes before retrying a claim. It can resume sooner if syncing progresses. Overview now distinguishes pending click reports from mismatched spent click counts.
-->

<!-- release-only -->
### 手动升级

从托盘退出助手后，将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留根目录的 `config.local.json` 和整个 `runtime/` 目录。若有待核对的操作，请保留 `pending.json`，使用原账号启动后台继续核对。
<!-- /release-only -->

## [0.3.8-beta.1] - 2026-12-29

### 测试版 · 自动领取与异常恢复

- 修复领取后桌宠显示的已消耗次数回退，导致助手一直等待的问题。账号数据长时间未同步时，助手会提示核对。
- 确认异常记录后，助手会跳过仍在冷却的宝箱，另一侧到期仍可领取。
- 确认点击数异常（70003）后，助手会等待 5 分钟再尝试领取。同步有进展时可提前恢复。总览会区分「等待桌宠上报点击数」和「等待桌宠同步已消耗次数」。

<!-- en
### Beta · Automatic claims and recovery

- Fixed a case where the helper kept waiting after the pet reverted its spent click count. If account data stays out of sync after a claim, the helper now prompts you to review it.
- After you acknowledge an issue, the helper skips a chest still on cooldown and can claim the other chest when ready.
- After you acknowledge a click count error (70003), the helper waits five minutes before retrying a claim. It can resume sooner if syncing progresses. Overview now distinguishes pending click reports from mismatched spent click counts.
-->

<!-- release-only -->
### 安装测试版

退出助手及其后台，将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录。若有待核对的操作，请保留 `pending.json`，使用原账号启动后台继续核对。正式版用户不会自动更新到此测试版。
<!-- /release-only -->

## [0.3.7] - 2026-12-28

### 更新内容

- 在「全局设置 → 运行偏好」开启「静默启动」，助手启动后直接进入托盘，不影响桌宠自动运行。
- 完整面板和迷你模式分别记住窗口大小与位置，可在「运行偏好」中一键重置。
- 需要人工核对或后台意外退出时，点击通知即可打开对应桌宠的总览。「异常通知」默认开启。
- 恢复自动检查更新。发现新版时「全局设置」会显示小圆点，不弹窗、不自动下载。
- 修复其他助手进程退出时可能导致更新中断的问题。

<!-- en
### What’s new

- Enable “Start in tray” under Settings → Behavior to hide the panel at startup. Each pet keeps its auto-run settings.
- The full panel and Mini remember their sizes and positions separately. Reset both under Behavior.
- Click a notification to open the pet’s Overview when a check needs your attention or a worker exits unexpectedly. “Issue notifications” is on by default.
- Automatic update checks are back. A dot on Settings signals a new version, with no pop-ups or automatic downloads.
- Fixed an issue that could interrupt updates when another helper process exited.
-->

<!-- release-only -->
### 如何升级

v0.3.6 用户可在「全局设置」依次点击「检查更新」「下载新版」「重启更新」。

手动升级请先退出助手及后台，将压缩包解压到原目录并覆盖同名文件，保留 `config.local.json` 和整个 `runtime/` 目录。
<!-- /release-only -->

## [0.3.6] - 2026-12-19

### 领取与核对

- 修复宝箱领取后长时间停在「检查中」的问题。若奖励、剩余次数或冷却状态持续不符，首次异常满 5 分钟且至少 3 次有效核对仍未通过时，助手会提示「需处理」。在完整面板或 Mini 点「重新核对」，只会查询原操作，不会再次领取。
- 修复领取回执缺失时，等待一段时间后无法点击「确认」的问题。确认前可查看桌宠名称、操作类型和时间。未核实的奖励不计入统计。
- 领取或补数待核对时切换账号，助手会保留记录，切回原账号即可继续核对。核对期间手动停止运行，重启后台后仍会保持停止。

### 运行总览与界面

- 查询失败时，总览会显示原因和重试倒计时。最近活动合并连续重试，运行记录保留每次详情。双桌宠的状态指示和托盘统计会区分「检查中」和「需处理」。
- 更新莉莉主题配色，加入百合侧栏和蝴蝶角标。改善小窗口和不同显示缩放下的布局，更新内容窗口新增版本日期和测试版标识。
- 「全局设置」中的更新选项改为「软件更新」。在「关于助手」底部可直接打开项目仓库、查看历史版本或反馈问题。

### 问题反馈与更新

- 在完整面板的任一页面，点击右上角的对话气泡即可查看已有反馈、报告问题或提出建议。问题表单会自动填写助手版本，以及能识别的桌宠版本和区服。
- 点「生成并复制」即可保存诊断包并复制到剪贴板。日志仅保存在本地，粘贴到公开的 GitHub 问题前请检查内容。提出建议无需日志。
- 从本版起，更新器会确认助手窗口是否成功打开。若自动重启失败或等待超时，会提示下一步操作，方便从原目录重新打开助手。

<!-- en
### Chest claims and verification

- Fixed claims getting stuck on “Verifying”. If rewards, remaining clicks or cooldowns still disagree after at least three checks spanning five minutes, the helper shows “Action required”. Select “Recheck” in the full panel or Mini to check the original claim without sending it again.
- Fixed “Confirm” becoming unavailable while waiting for a missing receipt. The prompt shows the pet, action and time. Unverified rewards stay out of the totals.
- Pending claims and refills are kept when you switch accounts. Switch back to the original account to resume verification. If you stop automation during a check, it stays stopped after the worker restarts.

### Overview and appearance

- Overview shows why a query failed and when it will retry. Recent activity groups consecutive retries while the full log keeps each attempt. Pet indicators and tray counts distinguish ongoing checks from issues that need attention.
- Refreshed the Lily theme with a new palette, lilies in the sidebar and a butterfly accent. Improved layouts for smaller windows and different display scales. Release notes now show dates and beta labels.
- In Settings, look for “Software update” under About. The links below it open the project repository, release history and feedback dialog.

### Feedback and updates

- Use the speech bubble at the top right of any page in the full panel to browse issues, report a problem or suggest a feature. Reports include the helper version and, when available, the pet version and region.
- “Generate and copy” saves a diagnostic ZIP locally and copies it to the clipboard. Review its contents before attaching it to a public GitHub issue. Suggestions need no logs.
- Starting with this version, the updater checks that the helper window opens. If the restart fails or takes too long, it explains how to reopen the helper.
-->

<!-- release-only -->
### 升级说明

v0.3.5 和 v0.3.6 测试版用户可在「全局设置」中检查更新。若更新后助手未自动打开，请先查看任务栏和托盘，确认助手已退出后再运行原目录中的 `WuwaTappoHelper.exe`。

手动升级时，先退出助手及其后台，将 Windows x64 压缩包解压到原目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录，以保留配置、领取记录和待核对的操作。
<!-- /release-only -->

## [0.3.6-beta.6] - 2026-12-19

### 测试版 · 领取核对与运行状态

- 修复部分领取长时间停在「检查中」的问题。单箱领取后服务器已扣除次数但桌宠本地状态迟迟未同步、双箱冷却冲突，或领取被拒绝后扣数或冷却异常时，助手会继续核对。从首次异常起满 5 分钟且至少 3 次有效核对仍不符时，助手会提示「需处理」。点「重新核对」只查原操作，不会再次领取。
- 领取或补数待确认时，切换账号会保留原记录。请切回原账号再处理。核对期间手动停止运行，重启后台后仍会保持停止。
- 服务器查询失败时，总览会显示原因和重试倒计时。最近活动合并连续重试，运行记录仍可逐条查看。双桌宠的状态指示和托盘统计也会区分正常核对与需要处理的异常。

### 问题反馈

- 点击运行总览右上角的对话气泡，或打开「全局设置 → 问题反馈」，可查看已有反馈、报告问题或提出建议。问题表单会预填助手版本，以及能确认的桌宠版本和区服。浏览器打不开时可复制链接。
- 「生成并复制」会将诊断 ZIP 保存到本地并复制到剪贴板，不会自动上传。如果剪贴板中的日志属于另一个桌宠，切换时会显示提醒。GitHub 附件公开，请检查后再粘贴。提出建议无需日志。

<!-- en
### Beta · Claim verification and status

- Fixed cases where claims stayed on “Verifying” because local spending had not synced after a single chest debit, double chest cooldowns conflicted, or a rejected claim left inconsistent balances or cooldowns. After at least three failed checks spanning five minutes, the helper shows “Action required”. “Recheck” verifies the original claim without sending it again.
- Switching accounts keeps pending claims and click refills on record. Switch back to the original account to review them. If you stop automation during verification, it stays stopped after a worker restart.
- Overview shows the cause of server query failures and a retry countdown. Recent activity groups consecutive retries while the full log keeps individual entries. Pet indicators and tray counts distinguish normal verification from issues requiring attention.

### Feedback

- Use the speech bubble in Overview or “Report an issue” in Settings to view issues, report a problem or suggest a feature. Bug reports include the helper version and, when verified, the pet version and region. If the browser fails to open, you can copy the link.
- “Generate and copy” saves a diagnostic ZIP locally and copies it to the clipboard without uploading it. A warning appears if the copied ZIP belongs to another pet. Review attachments before pasting them into a public GitHub issue. Suggestions need no logs.
-->

<!-- release-only -->
### 安装测试版

退出助手及其后台，将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录。若有待核对的操作，请保留 `pending.json`，使用原账号启动后台继续核对。正式版用户不会自动更新到此测试版。
<!-- /release-only -->

## [0.3.6-beta.5] - 2026-12-18

### 测试版 · 宝箱领取核对

- 修复单箱或双箱领取后，奖励数量或账号状态持续不符时一直显示「检查中」的问题。首次异常核验满 5 分钟且至少 3 次核验异常后，助手会提示「需处理」。单箱转人工前会再查一次，避免漏掉刚到账的奖励。
- 在完整面板或 Mini 中点「重新核对」，可继续查询原操作，不会再次领取。也可以在桌宠中核实后点「确认」归档。未核实的奖励不计入统计。
- 修复领取回执缺失时，等待一段时间后无法点击「确认」的问题。手动停止后重新核对，即使中途重启助手，核对完成后也会保持停止。
- 导出的诊断日志增加核验阶段、重试次数和奖励数量变化，方便排查领取异常。

<!-- en
### Beta · Chest claim verification

- Fixed single and double chest claims getting stuck on “Verifying” when inventory or account data stays inconsistent. The helper asks for review after at least three failed checks spanning five minutes. For a single chest, it checks once more for a late reward first.
- Use “Recheck” in the full panel or Mini to verify the original claim without sending it again. You can also check the reward in the pet app and select “Confirm” to archive the record. Unverified rewards do not count toward totals.
- Fixed “Confirm” becoming unavailable while waiting for a missing receipt. If you manually stopped automation before rechecking, it stays stopped even if you restart the helper during verification.
- Exported diagnostics now include verification stages, retry counts, and changes in reward quantities.
-->

<!-- release-only -->
### 安装测试版

退出助手及其后台，再将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录。若仍有待核对的领取，请保留 `pending.json`，使用原账号启动后台继续核对。正式版用户不会自动更新到此测试版。
<!-- /release-only -->

## [0.3.6-beta.4] - 2026-12-17

### 测试版 · 运行总览与操作核对

- 最近活动会合并同一原因的连续重连提示，显示最近时间和重试次数。只能确定次数下限时会标明「至少」。运行记录仍逐条显示。
- 待核对的领取、补充和合成会显示操作类型、时间及后台停止状态。确认弹窗补充实例名称，旧的平阶合成记录也能正确识别。
- 总览用「上次记录」标记历史可用次数。切换到未配置实例时，标签和数字颜色会一并重置。
- 更新内容窗口新增测试版标识和版本日期，统一弹窗按钮高度，改善中英文提示和小窗口排版。

<!-- en
### Beta · Overview and action review

- Recent activity groups consecutive reconnect attempts with the same cause and shows the latest time and retry count. Partial counts are marked “at least”. The activity log still lists individual attempts.
- Pending claims, refills, and synthesis now show the action, time, and whether the worker has stopped. The confirmation dialog identifies the pet, and older Same-Tier Synthesis records are labeled correctly.
- A “Last record” badge identifies historical click balances. The badge and number color reset when switching to an unconfigured pet.
- Release notes now show a beta badge and release dates. Dialog buttons have consistent heights, with clearer prompts and improved layout in small windows.
-->

<!-- release-only -->
### 安装测试版

请先处理待确认操作，退出助手及其后台，再将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录。正式版用户不会自动更新到此测试版。
<!-- /release-only -->

## [0.3.6-beta.3] - 2026-12-16

### 测试版 · 莉莉主题与操作确认

- 调整莉莉主题配色，加入百合侧栏和蝴蝶角标。增强按钮文字对比度，统一弹窗中确认与取消按钮的尺寸。
- 完整面板最小尺寸调整为 760 × 724，改善小窗口下总览卡片和确认提示的布局。
- 完整面板和迷你模式会按领取、补充或合成提示核对内容。出现「确认」按钮时，请先在桌宠中核对结果，再点击「确认」和「已核对」。记录暂时无法读取时，助手保留原记录并禁用确认。
- 若合成结果仍无法核实，弹窗会说明归档后将关闭自动升阶合成。活动记录会标明实际关闭的设置，离线确认后不再误报后台已恢复。

<!-- en
### Beta · Lily theme and action confirmation

- Updated the Lily palette, added lilies to the sidebar and a butterfly to the overview, improved button contrast, and matched the sizes of the primary and cancel buttons in dialogs.
- Raised the full panel’s minimum size to 760 × 724 to improve the layout of overview cards and prompts in small windows.
- The full and mini panels now explain what to check for claims, refills, and synthesis. Check the result in the desktop pet before selecting “Confirm” and “Checked”. If the record cannot be read, it is kept and confirmation is disabled.
- The dialog warns that archiving an unresolved synthesis turns off Automatic Enhance Synthesis. Activity shows when this setting was turned off and no longer reports a restart after offline confirmation.
-->

<!-- release-only -->
### 安装测试版

请先处理待确认操作，退出助手及其后台，再将 Windows x64 ZIP 解压到原助手目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录。正式版用户不会自动更新到此测试版。
<!-- /release-only -->

## [0.3.5] - 2026-12-12

### 宝箱领取与收获记录

- 修复领取调用异常后，助手长期停在核验阶段、无法继续自动领取和补数的问题。助手会尝试找回原回执，不会重复发送领取请求。若提示需要人工处理，请先在桌宠中核对结果，再点击「确认并继续」。
- 奖励已进入背包但账号数据仍在同步时，面板和领取记录会显示同步状态。累计领取次数在核验完成后更新。
- 「收获统计」的奖励获取记录可按宝箱或升阶合成筛选，也可同时搜索奖励名称。来源和名称只影响列表，统计仍按所选时段计算。

### 更新与诊断

- 修复重复点击「重启更新」导致更新器文件被占用，以及旧版缺少 `WuwaTappoHelper.exe.config` 时无法启动更新器的问题。
- 从「运行记录」导出的诊断包新增更新阶段和错误信息，方便排查更新失败。

<!-- en
### Chest claims and reward history

- Fixed a verification loop that could block automatic claims and refills after a failed chest call. The helper tries to recover the original receipt without resending the claim. If prompted, check the outcome in the desktop pet before selecting “Confirm and continue”.
- The panel and claim history now show when a reward is in your inventory but account data is still syncing. Claim totals update after verification.
- In Harvest, filter reward history by Chest or Enhance Synthesis and search by reward name at the same time. Only the date range affects the statistics.

### Updates and diagnostics

- Fixed updater startup failures caused by repeated restart clicks or a missing `WuwaTappoHelper.exe.config` in older installations.
- Diagnostic exports from the activity log now include update stages and error details.
-->

<!-- release-only -->
### 旧版无法启动更新时

请退出助手，将 Windows x64 压缩包解压到原助手目录并覆盖同名文件。保留 `config.local.json` 和整个 `runtime/` 目录，以保留配置、实例和领取记录。
<!-- /release-only -->

## [0.3.5-beta.1] - 2026-12-09

### 测试版 · 宝箱领取与恢复

- 修复领取调用异常后，原操作长期停在核验中并阻塞后续自动领取与补数的问题。助手会尝试找回同一操作的回执与领取前证据，再按扣数、冷却和背包增量核验。
- 如果原始证据已无法找回，助手会提示处理。请先在桌宠中核对结果，再点击「确认并继续」将该操作按结果未知归档。原请求不会重发，手动暂停状态继续生效。
- 当背包已确认到账、账号数据仍在同步时，面板和领取记录会显示当前阶段。累计领取在最终核验完成后更新。
- 首次调用失败和「客户端点击数异常」的具体原因仍在排查。遇到异常时，请从运行记录导出日志，并在 [Issue #8](https://github.com/kano0222/WuwaTappo-helper/issues/8) 反馈。

<!-- en
### Beta · Chest claims and recovery

- Fixed a recovery loop that could block later automatic claims and refills after a chest call failed. The helper attempts to recover the original receipt and pre-claim evidence, then verifies the click debit, cooldown, and inventory increase.
- If the original evidence is unavailable, check the result in the desktop pet and select “Confirm and continue” to archive the outcome as unknown. The original request is never resent, and a manual pause stays in effect.
- The panel and claim history distinguish rewards already seen in inventory from account data still syncing. Claim totals update after final verification.
- The cause of the initial call failure and the “Invalid client point count” message is still under investigation. If you encounter either, export the activity diagnostics and report them on [Issue #8](https://github.com/kano0222/WuwaTappo-helper/issues/8).
-->

<!-- release-only -->
### 安装测试版

退出助手后，将 Windows x64 ZIP 解压到原助手目录并覆盖分发文件。保留 `config.local.json` 和整个 `runtime/`，其中保存实例、运行记录、待确认操作和领取台账。正式版用户仍从正式版更新。此测试版用于收集实际运行反馈。
<!-- /release-only -->

## [0.3.4] - 2026-12-06

### 版本说明与更新

本节包含发布后的改进。

- 在「全局设置 → 关于助手」点击版本号，默认显示最近三个适用的正式版。Beta 中先显示当前 Beta，再补充最多两个正式版。可在原窗口展开更早的说明。
- 打开版本说明时通过 GitHub Raw 同步当前及历史条目，离线时使用缓存或随软件附带的说明。文案修订不会让已读说明再次自动弹出。
- 升级后按实际跨越的版本显示未读说明。正式版之间升级跳过 Beta。
- 关闭前台的版本说明时，焦点回到主面板。从后台关闭时，当前应用保留在前台。
- 检查更新遇到限流时，可按界面提示的时间重试。

<!-- en
### Release notes and updates

This section includes improvements made after release.

- In Settings → About, select the version number to see the three most recent applicable stable releases. In a beta, the current beta appears first, followed by up to two stable releases. Expand earlier notes in the same window.
- Opening release notes syncs current and past entries through GitHub Raw. Cached or bundled notes are available offline. Revisions do not reopen notes you have already read.
- After upgrading, the app shows unread notes for the versions crossed. Upgrades between stable releases skip betas.
- Closing release notes in the foreground returns focus to the main panel. Closing them in the background keeps the current app in the foreground.
- If an update check is rate-limited, retry at the time shown in the app.
-->

## [0.3.3] - 2026-12-06

### 面板与外观

- 重做完整面板和迷你模式，调整设置页及窗口控件布局。迷你模式保留启停、次数、宝箱进度和补充设置，窄窗口保留图标侧栏。
- 在同一个窗口管理最多两个桌宠，分别保留运行状态、设置和收获记录。可在顶部切换实例，也可从系统托盘分别启停。
- 新增莉莉主题，与经典、现代、夜间共四套主题。支持简体中文与 English 即时切换、自定义背景和界面不透明度调节。新安装默认使用莉莉，升级沿用已保存的外观。

### 次数、宝箱与收获

- 次数补充统一使用储备目标和补充速度，两项均可自定义，面板显示允许的数值范围。
- 新增自动升阶合成，适用于已适配的国服与国际服桌宠 1.0.6。可在离线时按实例配置，默认关闭。选材时预留每种收集物的最后一件，结果不明时保留原记录供核对。
- 完善收获统计、奖励获取记录和宝箱稀有度统计。奖励支持按名称搜索，可与时间筛选同时使用，覆盖所选时段的全部分页。
- 改善奖励记录和运行日志在搜索输入、清空和刷新时的响应。切换页面时复用已加载的奖励缩略图，并修复部分历史缩略图显示异常。

### 公告与更新

- 新增远程维护公告，可从全局设置、迷你模式和托盘查看，并通过 Windows 系统通知显示标题和摘要。修复未读托盘图标的透明边缘显示异常。
- 断网重启后仍可查看上次成功获取的有效公告。标为已读后清除未读提示，公告仍可查看。收到撤回结果后，该公告不再显示。
- 取消启动时和定期自动检查软件更新，保留「全局设置 → 检查更新」以及下载、安装功能。
- 升级后打开助手，可查看按功能分组的版本说明，支持中英文。

<!-- en
### Panels and appearance
- Redesigned the full panel and Mini, including the settings layout and window controls. Mini keeps start and stop controls, counts, chest progress, and refill settings. The icon sidebar remains visible in narrow windows.
- Manage up to two desktop pets in one window. Each instance keeps its status, settings, and reward history. Switch instances from the tabs and start or stop them separately from the Windows tray.
- Added Lily alongside Classic, Modern, and Night. Switch between Simplified Chinese and English without restarting, and customize the background and opacity. Fresh installs default to Lily, and upgrades retain saved appearance settings.
### Counts, chests, and rewards
- Set a custom reserve target and refill rate. The panel shows the accepted ranges for both.
- Added Automatic Enhance Synthesis for supported CN and Global desktop pet 1.0.6 clients. Configure it per instance, including while disconnected. It is off by default. Material selection reserves at least one of each collectible, and unconfirmed operations are kept for review.
- Improved reward statistics, acquisition history, and chest rarity statistics. Search by name across all pages in the selected date range.
- Improved responsiveness while typing, clearing searches, and refreshing reward and activity lists. The app reuses loaded reward thumbnails when switching pages. Some older reward thumbnails now display correctly.
### Announcements and updates
- Added remote maintenance announcements in Global Settings, Mini, and the tray. Windows notifications show a title and summary. Fixed transparency around the unread tray icon.
- The last successfully fetched notices remain visible after an offline restart. Marking a notice as read clears its unread indication and keeps the notice visible. A withdrawn notice disappears once the withdrawal is received.
- Removed automatic software update checks on startup and at intervals. You can still check, download, and install updates from Global Settings.
- When you open the app after upgrading, release notes are grouped by feature and available in both languages.
-->

<!-- release-only -->
### 升级说明

**从 v0.3.2 或 v0.3.3-beta.2 升级。** 可从「全局设置 → 检查更新」下载并重启更新。手动升级时，请先处理待确认操作并退出助手，解压 Windows x64 ZIP 覆盖分发文件，保留 `config.local.json` 和整个 `runtime/`。其中保存实例设置、外观、历史和待确认记录。

**次数补充设置迁移。** 旧暴力和连点器模式沿用各自已生效的参数。旧人类模式保留储备目标，补充速度从每秒 1 次开始。

如果从 v0.3.2 升级后未看到原来多开的桌宠，可用顶部「+」重新选择它原来的 `WuwaTappo.exe`，沿用该实例的数据。
<!-- /release-only -->

## [0.3.3-beta.2] - 2026-12-05

<!-- release-only -->
这是相对 v0.3.3-beta.1 的第二个公开测试版。v0.3.2 仍为稳定版。
<!-- /release-only -->

### 搜索与记录

- 奖励获取记录支持按名称搜索，可与时间筛选同时使用，并覆盖全部分页。
- 奖励和日志搜索均可一键清空。减少搜索和恢复完整列表时的界面重建，改善输入及清空时的响应。

### 设置与运行总览

- 莉莉成为默认主题，已保存的主题会继续沿用。
- 自动升阶开关可在未连接桌宠时设置。自动执行仍需连接兼容的桌宠，并保留材料及账号保护。
- 统一桌宠设置和全局设置的布局，在完整面板显示储备目标和补充速度的有效范围。

### 窗口与更新说明

- 修复窗口失焦后残留的悬停高亮，调整完整面板和 Mini 的窗口控制图标。
- 启动时的更新内容按功能分组，支持中英文，并沿用主面板的滚动样式。

<!-- en
### Search and records
- Search by reward name across all pages in the selected date range.
- Clear reward and log searches in one click. Reduced list layout work while typing and restoring the full results.
### Settings and overview
- Lily is the default theme. Previously saved themes carry over.
- Set the Automatic Enhance Synthesis preference while the desktop pet is offline. Synthesis still requires a compatible connection and retains material and account safeguards.
- Aligned the Pet Settings and Global Settings layouts and added the supported reserve and refill rate ranges to the full panel.
### Windows and release notes
- Fixed hover highlights lingering after the window loses focus and refined the full panel and Mini window controls.
- Startup release notes group changes by feature, support both languages, and use the main panel's scrollbar style.
-->

<!-- release-only -->
**从 Beta.1 升级。** 手动下载 Windows x64 ZIP，处理待确认操作并退出助手，然后解压覆盖程序文件。保留 `config.local.json` 和整个 `runtime/`，其中包括实例配置、历史和待确认记录。助手内的「检查更新」只提供正式版本。
<!-- /release-only -->

## [0.3.3-beta.1] - 2026-12-04

<!-- release-only -->
这是基于 v0.3.2 的公开测试版。v0.3.2 仍为稳定版。要体验测试版，请从 Releases 手动下载 Windows x64 ZIP。助手的「检查更新」只提供正式版本。
<!-- /release-only -->

### 面板与个性化

- 重做完整面板和迷你模式。完整面板集中显示运行总览、活动和收获，迷你模式保留常用状态、补充设置和启停。
- 一个面板可管理两个桌宠，分别保留后台状态和历史。顶部标签支持切换、重命名和删除，托盘可直接启停各实例。
- 更新助手图标。支持经典、现代、夜间和莉莉主题，以及中英文、自定义背景、磨砂效果和界面不透明度。

### 活动与收获

- 总览最多显示最近 30 条活动和 20 条收获。已收到回执但尚未核验的奖励显示「确认中」。
- 收获统计可按时段查看来源和分类数量。稀有度占比只使用已确认且稀有度已知的宝箱收集物。明细默认每页 20 条，可选 10、20 或 50 条。
- 改善实例切换与记录刷新速度，修复部分历史奖励缩略图和窗口位置取整漂移。可从运行记录导出诊断 ZIP。

### 次数补充与升阶

- 次数补充统一使用储备目标和补充速度，均支持自定义。旧暴力和连点器模式沿用已生效参数，旧人类模式保留储备目标，速度从每秒 1 次开始。
- 已适配的两服桌宠 1.0.6 可按实例开启自动升阶，默认关闭。选材时预留每种收集物的最后一件。结果不明时保留记录供核对。

### 公告与更新

- 重要公告可从全局设置、迷你模式和托盘查看。版本更新改为手动检查。

<!-- en
### Panels and appearance
- Redesigned the full panel and Mini. Mini keeps status, replenishment settings, and start and stop controls.
- Manage up to two pets in one panel. Each keeps its own status and history. Switch, rename, or remove instances from the tabs, and control each instance from the tray.
- Updated the app icon. Choose Classic, Modern, Night, or Lily, switch between Chinese and English, and adjust interface opacity over a custom frosted background.
### Activity and rewards
- The overview shows up to 30 recent activities and 20 recent rewards. Received rewards awaiting verification are marked as pending.
- Filter rewards by time and see their sources and collection counts. Rarity percentages use confirmed chest collectibles of known rarity. Choose 10, 20, or 50 records per page, with 20 by default.
- Improved instance switching and record refresh. Fixed some older reward thumbnails and window position drift. Export a diagnostic ZIP from the activity log.
### Replenishment and Enhance Synthesis
- Set a reserve target and replenishment rate. Existing Fast and Autoclicker settings carry over. Human mode keeps its target and starts at one click per second.
- Automatic Enhance Synthesis can be enabled per instance for supported CN and Global 1.0.6 clients. It is off by default. Material selection leaves the last copy of each collectible out of the plan, and unconfirmed results are kept for review.
### Announcements and updates
- Read important announcements in Global Settings, Mini, or the tray. App updates are checked manually.
-->

<!-- release-only -->
**升级。** 替换分发文件前先处理待确认操作并退出助手。保留 `config.local.json` 和整个 `runtime/`，其中包括实例设置、历史和待确认记录。

遇到问题可在「运行记录」导出诊断 ZIP，并通过「全局设置 → 问题反馈」提交。
<!-- /release-only -->

## [0.3.2] - 2026-11-30

- 修复 Wuwa Tappo 更新至 1.0.6 后，助手提示「暂不支持当前桌宠版本」的问题。
- 适配国服和国际服 1.0.6 的原桌宠宝箱倒计时。手动领取产生的旧计时到期后，助手再次领取该槽可刷新倒计时，另一槽继续按原时间计时。
- 切换登录后，旧领取请求迟到的登录过期回包不会清除新会话。

<!-- en
- Fixed a compatibility error after the desktop pet updated to 1.0.6.
- Updated chest cooldown handling for CN and Global 1.0.6. Claiming a slot after an older manual cooldown expires refreshes that slot without disturbing the other timer.
- A late expired-login response from a previous claim can no longer clear the new session after an account switch.
-->

## [0.3.1] - 2026-11-26

- 修复 Windows 重启后助手可能一直显示「状态未知」、启动受阻或退出时长时间等待的问题。
- 修复部分情况下桌宠已经打开，助手仍找不到可用调试入口的问题。启动和连接时会继续核实桌宠实例归属。
- 自动运行后保留面板。完整模式和迷你模式均新增「收起到托盘」按钮。
- 「最近活动」改用本机时间显示。领取记录在完成核验后仍保留原始回执时间。

<!-- en
- Fixed false unknown status, blocked startup, or long exit waits after restarting Windows.
- Improved discovery of a running pet's debug endpoint while keeping instance ownership checks.
- Auto-run leaves the panel visible. Both Full and Mini now have a button to hide to the tray.
- Recent activity uses local time. Verified claims retain their original receipt time.
-->

## [0.3.0] - 2026-11-26

- 新增迷你模式，可查看运行状态、统计和宝箱进度，也可启停后台和调整次数增加设置。每个助手实例会记住所选模式。
- 主窗口四边和四角均可拖动缩放。完整面板内容放不下时，可用滚轮查看下方设置，页面宽度保持一致。
- 桌宠已由其他助手接管时，启动失败会直接显示原因。普通和迷你面板统一显示「等待登录」等运行状态。
- 主动按 Tab 导航时显示按钮焦点提示。按 Alt 或切换窗口时保留已有焦点，避免突然出现描边。

<!-- en
- Added Mini with status, statistics, chest progress, background controls, and replenishment settings. Each instance remembers its view.
- Resize the main window from any edge or corner. Scroll the full panel when its content does not fit.
- Startup failures now identify when another helper owns the pet. Full and Mini use the same status labels.
- Keyboard focus rings appear when navigating with Tab. Alt and window switches preserve focus.
-->

## [0.2.9] - 2026-11-25

- 双箱同时到期时，第一箱收到成功回执后即可领取第二箱。
- 领取后及时更新冷却和最近活动。最终确认仍可能需要约一分钟，期间活动显示「确认中」。
- 助手领取时保留未上报的点击次数。
- 导出日志补充启动和切换账号时的领取判断时序。
- 更新检查暂时失败时，保留上次已确认的「已是最新」状态。

## [0.2.8] - 2026-11-19

- 修复桌宠更新至 1.0.5 后，助手提示“暂不支持当前桌宠版本”、无法继续运行的问题。

## [0.2.7] - 2026-11-16

- 修复部分电脑上桌宠已打开，助手却一直停在“正在重新连接桌宠”的问题。
- 导出日志补充连接失败分类，便于定位连接异常。

## [0.2.6] - 2026-11-15

- 新增“导出日志”，方便反馈卡顿、状态不更新等问题。
- 优化启动、停止运行和退出等操作的超时提示，区分后台响应异常、已退出和状态无法确认。
- 为过期的运行数据标注记录时间，后台恢复或操作确认后清除过时提示。

## [0.2.5] - 2026-11-14

- 暴力模式改为提前储备，支持自定义储备目标（1,000～99,999,999 次）和补充速度（1～2,000 次/秒），修改后即时保存并于下一轮操作生效。
- 自定义参数独立保存；无效输入不会生效，离开输入框时恢复上次有效值。
- 按 Enter 或点击输入框外部结束编辑，修复编辑后光标持续显示的问题。

## [0.2.4] - 2026-11-13

- 自动运行成功后，助手自动收进托盘。
- 新增更新内容窗口，更新后显示一次。
- 修复部分电脑无法识别已启动桌宠的问题。
- 修复桌宠退出时偶发的进程识别错误。

## [0.2.2] - 2026-11-12

- 自动领取增加到期后 3 秒的安全余量，减少临界时刻被服务器判定为“宝箱冷却中”而额外等待重试的情况。

## [0.2.1] - 2026-11-10

- 修复部分仅安装 .NET Framework 4.8 的电脑无法打开助手窗口的问题。
- 保留程序选择框的完整路径悬浮提示，鼠标不在框内时阻止焦点恢复触发提示。
- 删除模式参数区域底部的重复说明，缩减窗口默认高度。

## [0.2.0] - 2026-11-09

- 重新整理控制台布局、配色和间距，程序路径与“更改”入口合并，“多开”移至启动区域右上角，精简重复说明和悬浮提示。
- 运行控制简化为“启动后台／停止运行”，托盘同步使用相同操作；停止运行保留桌宠，再次启动可继续运行，桌宠已关闭时会重新打开。
- 新增“开机自启”和“自动运行”开关，面板与托盘均可设置；开启两项后，登录 Windows 时打开面板并尝试启动后台。若弹出管理员确认窗口，仍需选择允许。
- 新增累计领取宝箱统计，按桌宠分别保存，助手重启后保留；运行领取数量单独显示。
- 最近活动固定显示三条记录，补充手动操作和具体异常原因，移除重复异常展示。
- 修复连接恢复后仍显示失败、停止后无法更改程序路径，以及首次自动运行需要先手动启动一次的问题。
- 停止后再次启动会立即重新尝试连接和查询，同时保留服务器要求的等待时间；领取或补充结果不明时，继续保留记录和人工确认入口。
- 升级时保留 `config.local.json` 和整个 `runtime/`。启用“自动运行”后，更新完成重新打开面板时也会尝试启动后台。

## [0.1.17] - 2026-11-08

- 修复部分电脑上桌宠已正常启动、连接入口可用，但助手仍一直提示无法连接的问题。
- 连接检测增加实际连接验证，同时继续核实所选桌宠的进程归属，避免连接到其他程序。
- 启动诊断补充连接端口和最近一次检查错误，便于排查连接异常。

## [0.1.16] - 2026-11-06

- 新增程序内更新：发现新版后点击“自动下载”，下载并校验完成后点击“重启并更新”，无需手动解压覆盖。
- 更新时等待当前操作结束，协调同一目录下所有助手窗口和后台退出，保留配置、运行记录及待确认操作，完成后重新打开原窗口；后台需手动启动。
- 更新文件丢失或损坏时可重新下载，文件替换失败时尝试恢复旧版并提示结果。
- 底栏更新入口使用浅金色强调，统一各更新状态的按钮尺寸和对齐。
- 旧版用户首次升级仍需退出所有助手窗口及后台，保留 `config.local.json` 和整个 `runtime/`，再手动替换程序。检测和下载更新需要能够连接 GitHub。

## [0.1.15] - 2026-11-06

- 助手自动领取遇到“宝箱冷却中”（70006）时不再弹出桌宠置顶提示，仍核对拒绝结果并等待，不将冷却拒绝当作领取成功。
- 自动领取使用校验过的原接口地址和参数独立发出请求，仅跳过冷却提示；其他错误提示、手动领取和结果未知时禁止重发的规则保留。
- 已通过自动回归测试及国服、国际服 1.0.4 模块静态校验；尚未执行真实领取验证。
- 升级前退出所有助手窗口及后台，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.14] - 2026-11-05

- 支持国服与国际服同时托管：点击“连接另一个桌宠”打开独立窗口，再次选择同一桌宠会唤起已有窗口；直接打开助手仍唤起默认窗口。
- 每个桌宠独立保存模式、运行状态和待确认记录，连接前核实进程与端口归属，防止多个新版助手后台重复接管同一桌宠。
- 窗口与托盘增加桌宠标识，更新面板预览，并整理使用、开发和测试文档。
- 升级前退出所有旧版助手窗口及后台，保留 `config.local.json` 和整个 `runtime/`，再替换程序。多开使用同一份助手，无需复制目录。

## [0.1.13] - 2026-11-05

- 适配国服桌宠 1.0.4，修复环境标识不再导出后被误判为接口不兼容的问题。
- 未知版本仍会尝试连接并重新识别接口，校验通过即可运行；接口不兼容时暂停自动操作并重试检查。本次补充首次连接及运行中版本变化的回归测试。
- 验证范围：国服 1.0.4 已通过真实只读查询；国际服 1.0.4 已通过安装包接口静态校验，尚未完成实际连接验证。本次未执行真实补数、保存或领取测试。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.12] - 2026-11-04

- 正式支持国际服 1.0.3；此前测试版已收到用户正常运行的反馈。
- 连接和重连时核实所选桌宠路径；存在多个桌宠进程、运行路径不符或无法确认路径时停止连接，避免连接到另一个服的实例。
- 更新 README 和当前版本面板动态预览，补充国服、国际服使用说明。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.12-beta.1] - 2026-11-04

- 增加国际服 1.0.3 的环境识别，继续检查计数、保存和宝箱接口契约；国服与国际服的账号核对标识保持隔离。
- 国际服未导出用户状态查询入口，改用页面内的固定只读请求；登录凭据不返回助手，登录失效时需在桌宠内重新登录。
- 连接和重连时核实所选桌宠路径；存在多个桌宠进程、运行路径不符或无法确认路径时停止连接，避免连接到另一个服的实例。
<!-- release-only -->
- 此版本为国际服兼容性测试版，需手动下载；没有国际服账号，登录后的计数同步、宝箱领取及异常恢复尚待用户验证。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。测试步骤及反馈要求见 README 的“国际服测试版”。
<!-- /release-only -->

## [0.1.11] - 2026-11-04

- 连点器和人类模式支持选择储备目标：2,000 / 5,000 / 10,000 / 20,000 / 50,000 次，默认 2,000；切换模式保留参数，运行中调整自动生效。
- 连点器模式支持选择 100 / 500 / 1,000 次/秒的补充速度，默认 100；实际速度受操作确认耗时影响。
- 连点器和人类模式低于储备目标时按完整批次补充，最后一批可超过目标，达到或超过后停止补充；调低目标不会扣除已有次数。暴力模式保持一次补足至 2,000 次的原有行为。
- 统一参数下拉框、展开列表及退出确认框的暖色圆角样式，移除主滚动区域的默认虚线焦点框，并保留操作控件的键盘焦点提示。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.10] - 2026-10-30

- 在底栏版本按钮左侧增加 GitHub 图标和“反馈”入口，点击可打开仓库 Issues。
- 完善宝箱领取核验：结合奖励回执、背包数量增加、服务器扣数与冷却变化确认结果；证据不足时保留待确认记录，不重复领取。
- 改善计数保存恢复：保存失败后仅重试保存，不重新增加次数；保存期间发生输入或上报时尝试保存最新状态，底层写入未结束时避免重叠重试。
- 细分连接失败、接口不兼容、主窗口未就绪、保存失败及奖励待确认提示；领取确认后请求桌宠面板刷新。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.9] - 2026-10-30

- 适配桌宠 1.0.3：使用桌宠原生计数动作增加次数，修复旧补数入口移除后无法连接后台的问题；旧版仍沿用原有入口。
- 保留三种增加模式及原有领取流程；计数后校验实际增量并保存本地计数，保存失败、超时或期间状态变化时保留待确认记录，不自动重复计数。
- 验证范围：通过原生及桥接脚本自动检查、桌宠 1.0.3 只读探测，并完成增加 1 次的本地计数和保存验证；服务器结算、批量计数竞争及完整领取流程仍需实测。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.8] - 2026-10-29

- 连接或状态查询失败后，面板显示“立即重试”；网络恢复后可提前检查连接与最新状态，无需暂停再继续。
- 手动重试保留暂停状态和待确认操作，不重发结果未知的补数或领取；服务器限流、要求等待或安全间隔尚未结束时，按钮暂不可用。
- 手动重试前重新检查桌宠版本和接口，改善桌宠更新后的状态恢复。
- 升级前请完全退出助手，保留 `config.local.json` 和整个 `runtime/`，再替换程序。

## [0.1.7] - 2026-10-28

- 修复通过“启动后台”打开桌宠后，背包、图鉴、设置等面板无法打开的问题：使用随桌宠进程保留的调试启动参数，保持各窗口的 WebView2 参数一致。
- 保留用户原有的 WebView2 环境参数，不再整项清除代理、GPU 等设置；调试启动仅通过命令行覆盖调试地址和端口，仍只监听本机。
- 启动过程不再临时修改机器级注册表。升级请完全退出助手及桌宠，保留 `config.local.json` 和整个 `runtime/`，替换程序后重新启动。

## [0.1.6] - 2026-10-28

- 增加持续断线后的操作指引：前 60 秒等待自动重连，超过 60 秒仍找不到调试入口时，引导停止后台、从桌宠菜单正常退出，再启动后台；不会自动重启桌宠。
- 区分调试入口不存在、主窗口未就绪和接口不兼容。更新锁出现时提示等待更新；仅明确的接口契约检查失败才提示检查助手更新。
- 连接正常时保留“停止并恢复桌宠”；断线时显示“停止后台”，仅停止助手后台。执行前再次检查连接，避免连接变化导致误退出或启动桌宠；两种停止均保留待确认记录。
- 连接恢复后清除连接提示，继续核对待确认操作，并保留手动暂停。修复“模式已保存”等旧成功提示遮挡重连、更新等待或待确认说明的问题。

## [0.1.5] - 2026-10-28

- 宝箱领取改用桌宠自身接口，核对服务器扣数、对应宝箱冷却及本地保存结果，不再依赖领取按钮或动画。
- 检测桌宠版本变化后重新发现并校验接口，改善更新后的状态同步。
- 补齐首次连接失败、查询永久挂起及断线后的自动恢复；查询失败和限流时等待重试，已提交但结果未知的补数或领取不会自动重发。
- 按账号、操作编号和宝箱槽位核验领取结果；补数断线后核验原回执，证据不足时保留记录供人工核对。“确认并继续”会保留原记录，不重发原操作。
- 启动配置恢复或恢复记录保存失败时停止后台，避免通过自动重连继续运行。
- 自动核对期间支持从面板或托盘手动暂停，核对完成后保持暂停；补数成功与旧上报覆盖均显示在最近活动中。
- 本地开发构建使用独立递增的四位编号；README 聚焦用户操作，开发维护和测试说明分别整理到 docs/DEVELOPMENT.md 与 docs/TESTING.md。
- 验证边界：本地修复构建通过 454 项原生检查及 153 项 JS 检查或场景，桌宠 1.0.2 曾通过只读接口校验；当前接口真实领取、运行中升级、锁屏及休眠恢复等完整流程仍需实测。升级时完全退出助手，保留 config.local.json 和整个 runtime/。

## [0.1.4] - 2026-10-28

- 修复暴力模式在宝箱已到期、余额不足且领取入口未出现时持续等待的问题：现在会先补足到 2,000 次，再等待原领取入口就绪。
- 领取仍复用桌宠原按钮，并核对服务器扣除次数与宝箱冷却结果。

## [0.1.3] - 2026-10-27

- 仓库更名为 `WuwaTappo-helper`，同步文档和下载链接。
- 修正更新检查接口及发布页地址校验，适配新仓库名称。
- 使用 0.1.2 的用户需手动更新到此版本，之后可正常检查更新。

## [0.1.2] - 2026-10-27

- 点击窗口关闭按钮后，可选择退出或最小化到托盘；关闭提示框或按 Esc 取消操作。
- 移除标题栏额外的“退出助手”按钮，精简使用说明。
- 启动时及每 6 小时检查 GitHub 正式版本，支持手动检查；检查失败自动重试。
- PowerShell 构建和预览脚本改用英文提示，避免源码编码引起的乱码问题。
- README 新增使用模拟数据生成的界面动态预览。

## [0.1.1] - 2026-10-27

- 改善连接中断后的自动重连，以及桌宠主窗口尚未就绪时的等待处理。
- 改善补数回执确认，识别旧上报覆盖本地计数的情况。
- 精简使用文档，补充可写目录要求和验证范围说明。

## [0.1.0] - 2026-10-27

- 发布 C# WPF 便携版控制台，提供次数统计、宝箱倒计时和三种补数模式。
- 支持暂停、继续、停止并恢复桌宠，以及托盘运行。
- 增加待确认操作归档和恢复入口，保留日志及运行记录。
- 改善启动检查、查询失败重试和异常恢复。
- 通过 GitHub Actions 自动检查、构建并发布分发包。
