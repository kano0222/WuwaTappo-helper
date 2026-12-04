# Wuwa Tappo Helper

<p>
  <a href="https://github.com/kano0222/WuwaTappo-helper/releases"><img alt="最新版本" src="https://img.shields.io/github/v/release/kano0222/WuwaTappo-helper?label=release&style=flat-square&color=E05D44"></a>
  <a href="https://github.com/kano0222/WuwaTappo-helper/actions/workflows/build.yml"><img alt="构建状态" src="https://img.shields.io/github/actions/workflow/status/kano0222/WuwaTappo-helper/build.yml?branch=main&amp;label=build&amp;style=flat-square"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-22863A?style=flat-square"></a>
  <a href="https://qm.qq.com/q/V61pCZDPma"><img alt="QQ Group" src="https://img.shields.io/badge/QQ-测试群-0969DA?style=flat-square&logo=tencentqq&logoColor=white"></a>
</p>

Windows 上的 Wuwa Tappo 第三方后台助手，支持国服与国际服，可自动补充次数、领取宝箱并显示冷却进度。使用前请了解[官方用户协议](https://sdk.kurogames.com/pro/agreement/common/language_zh-Hans/terms_of_service)及账号风险。

## 下载与首次启动

1. 在 Windows 10 22H2 或 Windows 11（64 位，.NET Framework 4.8）上安装并登录桌宠。从 [Releases](https://github.com/kano0222/WuwaTappo-helper/releases) 下载 `WuwaTappoHelper-win-x64.zip`，解压到当前用户可写的目录。
2. 双击 `WuwaTappoHelper.exe`。助手会依次检查已保存的位置、正在运行的桌宠和已知安装位置。自动查找失败时，用总览的“选择程序”指定 `WuwaTappo.exe`。
3. 点击总览中的播放按钮，按需确认 Windows 管理员提示。助手优先连接已有桌宠。需要重新建立调试连接时，会尝试正常关闭并重启已确认归属的桌宠。连接后即可查看次数和宝箱进度。

默认在顶部显示“桌宠 1”。要同时使用两个桌宠，点击标签旁的“+”，确认实例名称和第二个 `WuwaTappo.exe` 的路径后再添加。右键点击标签可重命名实例，标签按添加顺序显示，各后台独立运行。

有两个实例时，将鼠标移到实例标签可看到删除按钮。请先处理待确认操作。删除会停止该实例的后台并清除该实例的助手设置与历史记录，桌宠安装和账号数据保留。再次添加原程序会从新实例开始。

## 日常使用

**完整面板**可设置补充参数、查看最近活动和收获、导出日志。**迷你模式**保留启停、统计、宝箱进度和次数设置。点击标题栏的收缩或展开图标切换，下次打开时恢复上次的视图。

**收获统计**显示当前实例的奖励名称、来源和获取时间，待核对的回执标记为「确认中」。最近收获也显示来源，奖励名称优先沿用对应桌宠客户端的语言。可按全部时间、今天和近 7 个本地日历日筛选。稀有度占比以所选时段内已到账、稀有度已知的宝箱收藏物为样本，并列展示宝箱基础概率。缺少明细的旧台账继续计入总览的累计领取。

**个性化**位于「全局设置」。经典是默认主题，可切换为现代或夜间。界面语言可选简体中文或 English，主题与语言即时切换。选好背景图片后，可以调整「界面不透明度」来改变卡片、导航栏和标题栏的底色。点击「恢复默认」清除背景。

![完整面板动态预览，展示模式切换和宝箱领取确认](docs/images/readme-motion.png)

![迷你模式预览，展示运行状态、宝箱进度和模式设置](docs/images/readme-mini.png)

图片无法显示时，可前往[Github项目主页](https://github.com/kano0222/WuwaTappo-helper#readme)查看。

### 次数与宝箱

在「次数补充」中设置储备目标与补充速度。两项均可选择预设值或输入整数。目标范围为 1,000～99,999,999 次，速度范围为 1～2,000 次/秒。自定义值按 Enter 或离开输入框时保存，后台在下一轮应用。每批完整执行，实际速度受确认耗时影响，次数可能略超目标。

旧版暴力模式和连点器模式沿用各自生效的参数。旧版人类模式沿用储备目标，速度从 1 次/秒开始，可在面板中调整。

每箱消耗 1,000 次，满足桌宠领取条件后自动领取。两箱都到期时依次处理。“已领取 · 确认中”表示已收到成功回执，助手还在核对到账结果。

### 窗口与后台

| 操作 | 效果 |
| --- | --- |
| 停止运行 | 暂停自动操作，保留桌宠和连接。点击“启动后台”继续。 |
| 关闭窗口 | 默认收起到托盘，后台继续运行。双击托盘图标可恢复面板。 |
| 退出助手 | 在托盘菜单选择“退出助手”，停止主窗口管理的后台并断开连接。桌宠保持运行。 |

可在助手全局设置的「关闭窗口时」改为「退出助手」。

在侧栏底部的「全局设置」或托盘菜单开启「开机自启」，可在登录 Windows 时打开助手主窗口。「桌宠设置」中的程序路径和自动运行按实例保存，主窗口启动时分别检查。升级时沿用已有实例目录和历史记录。

## 异常处理

- **连接失败或等待重试。** 检查桌宠登录状态和程序路径。助手会自动重试；持续失败时停止对应后台，正常退出该桌宠，再点“启动后台”。服务器要求的等待时间仍然有效。若提示启动诊断保存失败，检查助手目录的写入权限。
- **领取或补充结果待确认。** 等待自动核对。面板要求“确认并继续”时，先在桌宠核对次数、宝箱和奖励，再确认；后台已退出时再点“启动后台”。保留待确认记录可防止重发。切号或手动领取前，先暂停并等待在途操作核对完成。两边倒计时显示不一致时，以助手的最终确认记录核对领取结果。
- **状态长时间不更新或操作超时。** 在完整面板的「运行记录」页点击导出图标。保存后，助手会在资源管理器中选中诊断 ZIP。通过「全局设置」中的「问题反馈」或 [GitHub Issues](https://github.com/kano0222/WuwaTappo-helper/issues) 提交诊断 ZIP，并注明桌宠版本、国服或国际服、操作步骤和实际现象。

## 升级与数据

在完整面板的「全局设置」中点击「检查更新」。发现新版后选择「下载新版」，校验完成后点击「重启更新」。助手会等待当前操作结束，替换程序文件并重开原先打开的窗口。开启「自动运行」的实例在满足启动条件时会启动后台。

手动升级前先处理待确认操作，退出所有助手窗口及后台。用新版分发文件替换旧文件，**保留 `config.local.json` 和整个 `runtime/`**，其中保存各实例的配置、历史和待确认记录。移动助手目录时，先关闭“开机自启”，再在新位置启用。

[更新日志](https://github.com/kano0222/WuwaTappo-helper/blob/main/CHANGELOG.md) · [开发文档](https://github.com/kano0222/WuwaTappo-helper/blob/main/docs/DEVELOPMENT.md) · [测试与验收](https://github.com/kano0222/WuwaTappo-helper/blob/main/docs/TESTING.md)
