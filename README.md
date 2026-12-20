# Wuwa Tappo Helper

<p>
  <a href="https://github.com/kano0222/WuwaTappo-helper/releases"><img alt="最新版本" src="https://img.shields.io/github/v/release/kano0222/WuwaTappo-helper?label=release&style=flat-square&color=E05D44"></a>
  <a href="https://github.com/kano0222/WuwaTappo-helper/actions/workflows/build.yml"><img alt="构建状态" src="https://img.shields.io/github/actions/workflow/status/kano0222/WuwaTappo-helper/build.yml?branch=main&amp;label=build&amp;style=flat-square"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-22863A?style=flat-square"></a>
  <a href="https://qm.qq.com/q/V61pCZDPma"><img alt="QQ Group" src="https://img.shields.io/badge/QQ-测试群-0969DA?style=flat-square&logo=tencentqq&logoColor=white"></a>
</p>

Windows 上的 Wuwa Tappo 第三方后台助手，支持国服与国际服，可自动补充次数、领取宝箱并显示冷却进度。使用前请了解[官方用户协议](https://sdk.kurogames.com/pro/agreement/common/language_zh-Hans/terms_of_service)及账号风险。

## 下载与首次启动

[最新正式版](https://github.com/kano0222/WuwaTappo-helper/releases/latest) · [Windows x64 ZIP](https://github.com/kano0222/WuwaTappo-helper/releases/latest/download/WuwaTappoHelper-win-x64.zip)

1. 在 Windows 10 22H2 或 Windows 11（64 位，.NET Framework 4.8）上安装并登录桌宠。下载所选版本的 `WuwaTappoHelper-win-x64.zip`，解压到当前用户可写的目录。
2. 双击 `WuwaTappoHelper.exe`。自动查找失败时，在总览点击「选择程序」，指定 `WuwaTappo.exe`。
3. 点击总览中的播放按钮，按需确认 Windows 管理员提示。助手可能会重启桌宠以建立连接。连接后即可查看次数和宝箱进度。

同一个面板可管理两个桌宠。点击顶部「+」添加第二个 `WuwaTappo.exe`，右键点击标签可重命名。将鼠标移到标签上可删除实例。删除前请处理待确认操作，删除会停止该实例的后台并清除其助手设置和历史记录。

## 日常使用

**完整面板**提供总览、收获统计、运行记录和设置。**迷你模式**保留启停、次数设置和宝箱进度。点击标题栏的收缩或展开图标切换。

**收获统计**按实例显示助手领取的宝箱奖励和自动升阶合成结果。直接在桌宠中手动合成的结果不会自动记入助手。切换时段会同时更新统计和奖励获取记录。按来源（宝箱、升阶合成）筛选和搜索奖励名称只影响记录列表。稀有度占比以已确认、稀有度已知的宝箱收集物为样本。

**个性化**位于「全局设置」。可切换莉莉、经典、现代和夜间主题，选择简体中文或 English，并自定义背景和界面不透明度。

![莉莉主题的完整面板离线演示，展示次数补充和宝箱领取确认](docs/images/readme-motion.png)

![莉莉主题的迷你模式，展示运行状态、宝箱进度和补充参数](docs/images/readme-mini.png)

图片无法显示时，可前往 [GitHub 项目主页](https://github.com/kano0222/WuwaTappo-helper#readme)查看。

### 次数与宝箱

在「次数补充」中设置储备目标与补充速度。可选预设值或按面板提示输入整数。按 Enter 或离开输入框时保存。实际补充速度受确认耗时影响，储备可能略超目标。

每箱消耗 1,000 次，满足条件后自动领取。「已领取 · 确认中」表示已收到成功回执，助手还在核对到账结果。

「桌宠设置 → 自动升阶合成」按实例配置，默认关闭，支持已适配的国服和国际服桌宠 1.0.6。收起桌宠的功能面板后，助手可在领取间隙选用同品类、同稀有度的 10 件重复收集物升阶。选材时会预留每种收集物的最后一件。结果无法核实时，对应实例会暂停自动操作。

### 窗口与后台

| 操作 | 效果 |
| --- | --- |
| 停止运行 | 暂停自动操作，保留桌宠和连接。点击面板播放按钮或托盘菜单的「恢复运行」继续。 |
| 关闭窗口 | 默认收起到托盘，后台继续运行。双击托盘图标可恢复面板。 |
| 退出助手 | 在托盘菜单选择“退出助手”，停止主窗口管理的后台并断开连接。桌宠保持运行。 |

可在助手全局设置的「关闭窗口时」改为「退出助手」。

右键点击托盘图标，可分别查看和启停各实例。「开机自启」在登录 Windows 时打开助手窗口。「自动运行」按桌宠设置，在打开助手且满足启动条件时启动对应后台。

## 异常处理

- **连接失败或等待重试。** 检查桌宠登录状态和程序路径。助手会自动重试；持续失败时停止对应后台，正常退出该桌宠，再点“启动后台”。服务器要求的等待时间仍然有效。若提示启动诊断保存失败，检查助手目录的写入权限。
- **操作结果待确认。** 等待自动核对。补数或领取需要人工确认时，请保持桌宠连接并切回原账号。领取核对超时后，点「重新核对」可再查一次原操作，不会重新领取。出现「确认」按钮时，先按提示在桌宠中核对结果，再点击「确认」和「已核对」。未核实的领取会归档，不计入统计。若仍无法核实合成结果，确认会归档记录并关闭自动升阶合成。后台已退出时需手动启动。若记录无法读取，请稍后重试，仍有问题时导出日志。切号或手动领取前，先暂停并等在途操作核对完成。
- **状态长时间不更新或操作超时。** 先保留现场，在重装或清理文件前按下方步骤生成诊断日志。

### 问题反馈

在完整面板的任一页面，点击右上角的对话气泡，或打开「全局设置 → 问题反馈」。默认使用当前桌宠，有两个桌宠时可在弹窗中切换。

- **反馈问题**：可直接描述现象和发生时间。遇到运行异常时，建议先点「生成并复制」，再将 ZIP 粘贴到问题描述中，或点「打开位置」拖入文件。已有相同问题可点「已有反馈」回复原帖。
- **提出建议**：填写希望改进的地方即可，无需日志。

切换桌宠不会替换剪贴板里的日志。遇到其他桌宠的日志提醒时，请复制当前桌宠的 ZIP 再粘贴。浏览器打不开时，可点「复制链接」手动访问。复制链接会替换剪贴板中的文件，需要上传时可点「再次复制」。

日志保存在安装目录下的 `runtime/feedback`，不会自动上传。**GitHub 内容公开，提交前请检查附件，勿附上配置文件或整个运行目录。** 保存失败可重试或另存。生成途中关闭弹窗不会自动复制，助手退出前可重新打开并点「再次复制」。只需导出文件时，可用「运行记录」右上角的下载按钮。

## 升级与数据

旧版本能正常使用时可以继续使用。维护公告可从全局设置或托盘查看。迷你模式提供未读公告入口，标为已读后仍可在全局设置查看有效公告。

在「全局设置 → 检查更新」查询正式版。选择「下载新版」，校验完成后点击「重启更新」。在「全局设置 → 关于助手」点击版本号可查看更新内容，离线时仍可阅读已有说明。

更新已安装但看不到主窗口时，先查看任务栏和系统托盘。如果助手已退出，从原目录打开 `WuwaTappoHelper.exe` 即可，无需重装。反馈启动问题时，请附上提示中的退出码。

手动升级前先处理待确认操作，退出所有助手窗口及后台。用新版分发文件替换旧文件，**保留 `config.local.json` 和整个 `runtime/`**，其中保存各实例的配置、历史和待确认记录。移动助手目录时，先关闭“开机自启”，再在新位置启用。

从 v0.3.2 升级后，如果原来多开的桌宠未出现在顶部，点击「+」重新选择它原来的 `WuwaTappo.exe`。助手会沿用该实例的设置、历史和待确认记录。

## 素材来源

「莉莉」主题素材取自 Caaaaarrot 的[《愿美梦永不落幕》](https://www.bilibili.com/opus/1270160629918859270)和 Mihan 的[《Lily》](https://www.pixiv.net/artworks/152733691)。

[更新日志](https://github.com/kano0222/WuwaTappo-helper/blob/main/CHANGELOG.md) · [开发文档](https://github.com/kano0222/WuwaTappo-helper/blob/main/docs/DEVELOPMENT.md) · [测试与验收](https://github.com/kano0222/WuwaTappo-helper/blob/main/docs/TESTING.md)
