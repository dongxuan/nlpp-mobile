# HarmonyOS 开发与折叠屏验证

鸿蒙版 **0.1.0**（Git 标签 `harmonyos-v0.1.0`）使用团结引擎 OpenHarmony 目标、ARM64 和 IL2CPP。导出时单独设置鸿蒙版本号，完成后恢复工程原设置。验证设备为 Mate X7，系统为 HarmonyOS 7（API 26）。项目仍保留上游 Unity 版本设置。团结引擎 1.11.3 和 DevEco Studio 26.0.1 已生成 ARM64 调试 HAP。构建检查、签名验证和真机验收分别进行。

## 设备参数

通过 HDC 只读采集以下显示参数。所有状态的密度均为 3.125，活动显示模式为 120 Hz。这些数值用于回归测试，实际渲染帧率尚未测量。

| 设备状态 | 显示宽 × 高（px） | 实时折痕（左、上、宽、高，px） | 当前布局 |
| --- | --- | --- | --- |
| 折叠外屏 | 1080 × 2444 | 无 | 按安全区缩放 |
| 完全展开 | 2210 × 2416 | 1024, 0, 162, 2416 | 居中竖屏，允许画面跨折痕 |
| 书式半折叠 | 2210 × 2416 | 1024, 0, 162, 2416 | 沿竖向折痕分区 |
| 桌面半折叠，旋转 270° | 2416 × 2210 | 0, 1024, 2416, 162 | 沿横向折痕分区 |

设备在竖屏时仍报告横向的原始面板折痕。使用 [Display.getLiveCreaseRegion()](https://developer.huawei.com/consumer/en/doc/doccenter-references/api/js-apis-display/) 取得随旋转更新的区域，再减去窗口原点。编译该接口需要 API 20 或更新版本的 SDK。

## 构建

1. 按[团结引擎安装说明](https://docs.unity.cn/cn/tuanjiemanual/1.9/Manual/openharmony-downloadandinstall.html)准备带 OpenHarmony Build Support 的编辑器、SDK、Node.js、OpenJDK，以及 DevEco Studio。首次打开建议在干净的分支副本上操作，单独检查编辑器自动升级的差异。启动资源按[开发者指南](developer-guide.md)准备。

   Windows 上可使用团结引擎 1.11.3（2022.3.62t20）的独立工程副本。只在副本中接受包升级，使用编辑器自带的 URP 14.2.0-t1，保留仓库定制的 glTFast。若 Windows 不允许创建符号链接，将 `unity-assets/bootstrap/LovePlusDemo/` 的内容连同元数据复制到副本的 `Assets/Resources/LovePlusDemo/`，将 `unity-assets/bootstrap/AppIcon/` 下的图标复制到 `Assets/LovePlusDemo/Art/`。使用本地嵌入的第三方包时，如果没有安装 NUnit，可在副本里把这些依赖的 `Tests` 目录及其对应元数据改名为 `Tests~`、`Tests~.meta`，避免把包自身的测试编入应用。

   启动 JSON 参与资源包的 SHA-256 校验，必须保留仓库中的 LF 换行。已有 Windows 工作区如果早于 `.gitattributes`，可用 `git ls-files --eol 'unity-assets/bootstrap/**/*.json'` 检查。若显示 `w/crlf`，请在独立的构建副本中从 Git 原始文件恢复这些 JSON 后再导出，保留原工作区改动。不要禁用运行时材质校验。

   如果使用内置渲染管线且导出报告 `No URP Asset collected`，仅在鸿蒙副本的 `Assets/UniversalRenderPipelineGlobalSettings.asset` 中关闭 `Strip Unused Variants`。无需为其他平台改变渲染管线。

   编辑器默认使用 External Tools 中的配置。使用独立工具目录时，可在启动编辑器前将 `LOVEPLUS_OHOS_TOOLS` 设置为包含 `SDK/`、`OpenJDK/` 和 `Nodejs/` 的目录。DevEco 的构建工具单独使用 `DEVECO_SDK_HOME` 指定的 SDK。
2. 将 `OHOS_NDK_HOME` 指向 SDK 下包含 `build/cmake/ohos.toolchain.cmake` 的 `native` 目录，按[华为 CMake 指南](https://developer.huawei.com/consumer/en/doc/harmonyos-guides/build-with-ndk-cmake/)使用 SDK 内置的 CMake 和 Ninja。执行以下命令。

```sh
python -m tools.LovePlusBuildVorbis --platform openharmony
```

3. 检查 `Assets/Plugins/OpenHarmony/arm64-v8a/libloveplus_vorbis.so` 在 Inspector 中仅启用 OpenHarmony ARM64。检查 `LovePlusBridge.etslib` 作为 OpenHarmony 插件导入。二进制和签名文件不入仓。
4. 在团结引擎切换到 OpenHarmony 后，执行 **LovePlus → Release → Export Offline OpenHarmony Project**。本次验证的命令行参数为 `-batchmode -nographics -quit --burst-disable-compilation -buildTarget OpenHarmony -executeMethod LovePlus.Demo.Editor.LovePlusOfflineBuilder.BuildOpenHarmonyFromCommandLine`，另传入 `-projectPath` 指定副本。使用上游 Burst 1.8.21 时保留禁用 Burst 的参数，该版本在 OpenHarmony 增量导出时可能在 `AsyncPluginsFromLinker` 回调中产生空引用。播放器仍使用 ARM64 IL2CPP。鸿蒙示例包名为 `org.example.nlppmobile`，与 Android 包名分开，桌面名称为「NLPP 鸿蒙版」。两端数据独立。若安装报 9568276，先核对是否使用了旧包名，勿卸载已有客户端。变更包名后需要在 DevEco 重新生成绑定新包名的调试描述文件。如签名要求不同包名，可通过 `LOVEPLUS_OHOS_BUNDLE_ID` 覆盖默认值。
5. 在仓库根目录准备 DevEco 工作副本。下例假设编辑器使用 `Builds/OpenHarmony/Project` 作为工程根目录。若直接从仓库导出，可把输入改为 `Builds/OpenHarmony/DevEco` 并为输出另选空路径。脚本针对团结 1.11.3 导出的标准 JSON 模板，使用 DevEco 自带的 SDK 26.0.1，将最低版本设为 API 20。已有输出不会被覆盖。

```powershell
python tools/openharmony/deveco.py prepare Builds/OpenHarmony/Project/Builds/OpenHarmony/DevEco Builds/OpenHarmony/DevEco
```

6. 在 DevEco Studio 打开输出目录。通过 **File → Project Structure → Project → Signing Configs** 给连接的设备配置调试签名。将证书和密钥保存在仓库外的个人目录。若使用独立的 `.sign/sign-config.json5`，请确认 `build-profile.json5` 中的目标产品设置了 `"signingConfig": "default"` 并且名称与独立签名配置一致。不要复制签名材料到源码目录。先确认 UIAbility 已调用 `nlppHost.attach` 和 `detach`，并检查 `TuanjieJSScriptRegister.ets` 已注册 `RegisterLovePlusBridge`。
7. 可在 IDE 构建，也可配置 DevEco 的 Node.js、JBR、OHPM 和 Hvigor 环境后在 PowerShell 运行以下命令。无签名配置时产生 `entry-default-unsigned.hap`，不能直接安装到手机。签名完成后改为检查对应的 signed 文件。验包脚本核对 CRC、应用 ID、应用与入口及启动窗口图标、手机类型、ARM64 ELF 库、主场景、元数据、ArkTS 字节码及包内材质配置是否与 LF 原件一致，不检验签名或设备授权。

```powershell
Push-Location Builds/OpenHarmony/DevEco
ohpm install
hvigorw --mode module -p product=default -p module=entry@default -p buildMode=debug assembleHap --no-daemon
Pop-Location
python tools/openharmony/deveco.py verify Builds/OpenHarmony/DevEco/entry/build/default/outputs/default/entry-default-unsigned.hap
```

如覆盖了包名，验包时传入 `--bundle` 和导出时使用的包名（`bundleName`）。不要填写数字 APP ID。
8. 用 SDK 的 `hdc list targets -v` 确认 USB 连接和授权，在 DevEco Studio 运行。文件传输设备或单独的 UART Ready 记录不能证明调试连接已建立。

### 图标与签名

`prepare` 将 Android 构建使用的 `unity-assets/bootstrap/AppIcon/NewLovePlusAppIcon.png` 复制到应用图标、主 Ability 图标和启动窗口图标。验包同时检查清单引用与 PNG 内容。DevEco 可能将两处桌面图标缩至 512 × 512，此时使用 Pillow（10 或以上）核对四通道像素差异，启动窗口仍要求原始文件逐字节一致。再次从引擎导出时需重新执行该步骤。

调试包有期限。应对实际交付的 HAP 使用 SDK 的 `hap-sign-tool verify-app`，核对应用叶证书及 Profile 的有效期、包名和调试设备，以较早的截止时间安排续签。证书链中的根证书日期不能代表应用有效期。更新调试证书时需同步更新 Profile，详见[华为调试证书说明](https://developer.huawei.com/consumer/cn/doc/app/agc-help-add-debugcert-0000001914263178/)。保留原包名及签名身份，先备份数据，再验证覆盖安装。禁止将设备标识、签名文件或完整校验输出提交到仓库。

## 运行方式

- [系统文件选择器](https://developer.huawei.com/consumer/en/doc/harmonyos-references/js-apis-file-picker/)只读取选中的文件。临时副本放在应用缓存，校验与安装沿用现有离线导入器。优先验证不包含平台专用 Unity Bundle 的完整资源包。带 Unity 索引的包必须标记为 `OpenHarmony`，现有 Android 和 iOS Bundle 不可混用。旧版分包命令没有新增鸿蒙发行目标。
- `LovePlusHarmonyDisplay` 根据窗口、安全区和[系统折痕](https://developer.huawei.com/consumer/en/doc/harmonyos-references/js-apis-display/)调整相机、UI 和导入界面。保留 240 个逻辑单位宽度，至少为选档页提供 525 个逻辑单位高度。内屏两侧保留空白。窗口尺寸变化不会主动重载场景。系统销毁进程后的恢复行为另需实测。
- 半折叠时仅使用与当前窗口相交的折痕，选择较大一侧，等宽优先左侧，等高优先上方。无折痕信息时使用窗口安全区。使用系统动态像素尺寸，机型标称分辨率只用作测试输入。
- 本轮未接入系统相册写入、存档 ZIP 选择/导出或 Android 专属图形后端切换。

## 本地回归

在仓库根目录运行以下命令。PowerShell 测试编译实际 C# 布局、平台判断及工程注入代码。Node.js 22.13+ 测试用模拟的系统服务执行 ArkTS 逻辑。两者均不能代替完整编辑器和设备测试。

```powershell
./tests/test_openharmony.ps1
node --test tests/openharmony_host.test.mjs
python -m unittest tests.test_repository_handoff tests.test_openharmony_icons tests.test_offline_release
```

### 保存弹窗、转场与输入回归

将编辑器目标切到 OpenHarmony 后执行 `-executeMethod LovePlus.Demo.Editor.LovePlusHarmonySaveDialogSmoke.Run`。测试创建比设备根画布排序更高的竖屏画布，使用实际的房间保存窗口和按钮验证取消、保存后留在房间、保存并返回标题。保存回调只递增计数，不读写玩家数据。

同一测试还检查隐藏页面创建浮层后的排序与射线检测、嵌套画布共用转场、三种画布宽度下的摄影拖动比例、剧情等待期间点击留白以及互动手势越界后的恢复。编辑器通过模拟输入检查逻辑，不能代替以下真机复测。

- 在内屏和半折叠状态打开礼物、约会、商店和教程，检查遮罩能否拦截底层按钮。
- 打开物品详情后改变折叠状态，在面板外点击关闭。检查约会准备、双画面背景和互动特效仍与游戏区域对齐。
- 连续切换睡觉、设置、地图和摄影，在转场中检查快门与菜单输入。等待剧情触摸时点击留白，确认剧情仍等待有效输入。

房间会在弹窗打开时隐藏主页控件。确认框和触控遮罩必须一起置于 `LovePlusHarmonyDisplay.ContentCanvas` 的最上层。挂在设备根画布的最后一个子节点仍会被独立排序的竖屏背景覆盖，表现为只剩方格背景。在 Mate X7 外屏已验证首次取消能恢复自宅，重新打开后可保存并返回主菜单。游戏日志确认写入成功，选档缓存的版本随之更新。后续回归还应覆盖半折叠时打开保存窗口并在窗口可见时切换屏幕。

## Mate X7 真机验证范围

已在 HarmonyOS 7 上使用调试签名安装独立包名的客户端。已确认系统文件选择、资源导入进度和覆盖安装后复用本地资源。修复启动配置换行后，外屏可进入主菜单。完全展开时主菜单居中，书式半折叠时移至左侧，横向悬停时移至上方，六个按钮均可见。横向悬停下实测可进入游戏设置并返回。合盖会受系统锁屏行为影响，解锁后已确认主菜单恢复。这组切换中应用进程没有变化。

启动配置换行导致的材质哈希异常已纳入验包检查。首次导入后的场景重载曾记录一次空引用，保留资源更新后未重现，仍需在空白测试环境复验。以下清单用于后续完整验收。

按[华为规格](https://consumer.huawei.com/cn/phones/mate-x7/specs/)覆盖两种屏幕，并在系统实际窗口中确认可见范围。记录系统版本、窗口尺寸、折叠状态和复现步骤。不要保存设备标识符或个人文件路径。

| 状态或动作 | 验收重点 |
| --- | --- |
| 外屏 1080 × 2444 冷启动 | 摄像头和手势区避让，资源选择、取消、空间不足提示，重启后可用 |
| 内屏 2210 × 2416 及旋转 | 场景与按钮同中心，选档底栏、弹窗和图库边角完整，触点与视觉位置一致 |
| 外屏 → 内屏 → 外屏连续切换 | 标题、设置、导入、对话各重复 5 次，检查进度、音频、动画、滚动位置及重复输入 |
| 半折叠书式及桌面悬停 | 折痕不压住按钮，折痕两侧边界点击无误触，完全展开后回中 |
| 分屏、悬浮窗、拖动窗口 | 检查不同偏移量，折痕位于窗口外时不切分，跨折痕时正确换边 |
| 锁屏、后台恢复、合盖和重开 | 检查音频暂停与恢复、页面状态、临时文件、进度保存和系统进程回收后的冷启动 |
| 连续运行 | 记录两块屏的帧率、发热、内存峰值及音频解码结果 |
