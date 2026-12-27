# nlpp-mobile (New Love Plus+ Mobile)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Unity](https://img.shields.io/badge/Unity-2022.3.62f3c1-black.svg)](ProjectSettings/ProjectVersion.txt)
[![Platform](https://img.shields.io/badge/Platform-Android%20ARM64%20%7C%20iOS%20(WIP)-green.svg)](docs/guide/player-guide.md)

任天堂 3DS《New Love Plus+》的移动端开源重实现，面向现代手机竖屏单屏体验，搭配跨平台本地离线资源构建工具。

[免责与商标声明](#免责与商标声明) · [关于项目](#关于项目) · [上手游玩](#上手游玩) · [扩展与自定义](#扩展与自定义) · [参与开发](#参与开发) · [已知问题](#已知问题) · [赞助支持](#赞助-token)

---

## 免责与商标声明

> - **商标与知识产权归属**：「**LOVEPLUS（ラブプラス）**」「**NEW LOVEPLUS+（NEWラブプラス+）**」「**KONAMI**」以及原作相关的作品名称、角色名称、设定与标识，均为**株式会社科乐美数字娱乐（Konami Digital Entertainment Co., Ltd.）**的商标、注册商标或受著作权保护的知识产权；「**Nintendo 3DS（ニンテンドー3DS）**」及相关标识为**任天堂株式会社（Nintendo Co., Ltd.）**的商标或注册商标。其余提及的第三方产品与公司名称亦归其各自权利人所有。
> - **非官方与无关联声明**：本项目（**nlpp-mobile**，客户端显示名称 **NLPP**）为独立发起的**非官方、非商业开源引擎重实现与跨平台互操作技术研究项目**，与 KONAMI、Nintendo 或任何相关权利人**不存在任何隶属、合作、授权、赞助或背书关系**。仓库与文档中提及上述商标及产品名称，仅用于客观指明技术兼容对象（指示性合理使用 / Nominative Fair Use），绝无冒充官方产品或侵害权利人商标权与著作权之意。
> - **零版权素材分发**：**本代码仓库、构建工具及所有公开发行的客户端安装包均不包含、不内置、不分发任何受版权保护的原版游戏文件**（不含 ROM、镜像、`code.bin`、原版贴图、3D 模型、角色 CG、语音、音乐、剧情文本或商业字体）。
> - **合法自备镜像与个人自用边界**：游玩前您必须**自行合法拥有原版 3DS《New Love Plus+》（`CTR-P-BLPJ`）正版卡带**并自备已解密转储镜像，在本地电脑通过离线资源构建器（`NLPPResourceBuilder`）生成 `.lpk` 资源包后导入个人手机。本地提取与生成的各类资源文件**仅限个人本地备份与离线自用，严禁上传网盘、公开传播、捆绑分发或用于任何商业用途**。
> - **社区红线与权利人联络**：**严禁在 Issues、PR 或社区讨论中索要、上传或分享盗版镜像、解密密钥、成品资源包及商业版权素材。** 我们高度尊重知识产权，若相关权利人对本仓库内容有任何关切或异议，请随时联系维护者处理。
> - **开源许可与免责条款**：本项目原创源码基于 **[MIT License](LICENSE)** 按「现状（AS IS）」免费开源发布，不附带任何明示或暗示担保，作者不对使用本项目产生的任何直接或间接损失（包括存档异常、设备兼容性或第三方签名风险）承担责任；第三方开源库与字体（SIL OFL 1.1）许可详见 [`licenses/README.md`](licenses/README.md) 与 [`licenses/THIRD_PARTY_LICENSES.txt`](licenses/THIRD_PARTY_LICENSES.txt)。

---

## 关于项目

本项目试图还原3DS上的原作，我个人能力有限，目前还原度也许只有 60-70%，原版游戏也十分复杂，本项目与其说是移植，不如说是使用原版游戏资源，
将原版游戏仿写了一遍。本项目依然只是一个预览版，存在大量 BUG，和原版逻辑不一致的地方，以及遗留掉的功能，糟糕的性能问题，手机的兼容性问题。
大家不要抱有太高期待，真的太难了，太难了。

本项目特点：
- **完整系统还原**：覆盖朋友模式、恋人实时 / Skip 模式、回想模式、日程规划、邮件、电话预约、约会、旅行、抚摸与接吻互动、图库、地图、相册、L+ 与设置等完整体验。
- **全本地离线打包**：提供 macOS / Windows 免环境桌面构建器，无需安装 Unity 或 Python，本地将 3DS 镜像（及可选汉化补丁）打包为 `.lpk`，Android 与 iOS 通用。
- **Android 画质与本地备份**：可独立调整 3D 分辨率、帧率、抗锯齿和头发画质，也可在「数据管理」导出或恢复全部存档。导入会覆盖全部槽位，详见[玩家指南第 4.1 节](docs/guide/player-guide.md#41-android-手机安装-apk-与导入-lpk)。
- **原版 3DS 存档导入**：支持将 3DS（Checkpoint / JKSM）或 Azahar 模拟器导出的 Save + ExtData（ZIP）只读导入至 6 槽位存档，保留进度、邮件、房型与个人相册。
- **支持高清重绘资源**：支持按需加载自制的高清重绘资源，未替换部分自动回退原版画面，并可在设置中自由开关高清画面、背景虚化与字体。

项目的未来：
还希望大家 fork，我希望本项目未来能支持自定义剧情，能完善对齐原版游戏，支持更精细的模型，能加入 AI 互动，能利用手机的诸多能力。这个项目，目前只是一个很小的开始，本人估计也不能一直陪着项目走下去，感谢社区各位大佬的努力了。

想进一步了解内部设计与模块划分，可阅读 **[系统架构总览](docs/architecture/overview.md)** 或查看 **[全部文档索引](docs/README.md)**。

---

## 上手游玩

普通玩家不需要配置任何开发环境，三步即可离线开玩：

1. **在电脑上生成资源包**：从 Releases 下载 **NLPP Resource Builder**（macOS / Windows），按界面五步向导选择自备已解密 3DS 镜像及可选汉化补丁（目前仅在 [YuriYuriLove/NLPPCHN](https://github.com/YuriYuriLove/NLPPCHN) 补丁下测试过），生成 `.lpk` 资源包。
2. **安装客户端并导入 `.lpk`**：
   - **Android（8.0+ / ARM64）**：安装 `NLPP.apk`，把 `.lpk` 传到手机（如 `Download/` 目录），打开游戏点 **「选择资源包」** 选中即可，无需手动解压。
   - **iOS（持续适配中）**：暂未上架 App Store，需自行搜索 `.ipa` 签名安装方法（或使用 Mac + Xcode 编译安装），安装后将 `.lpk` 放进系统「文件」App 并在游戏内选择导入。
3. **日常升级与存档导入**：常规版本更新直接覆盖安装新版即可，无需重打 `.lpk`，原有存档与资源全部保留；已有 3DS 存档可在游戏内「数据管理」直接只读导入。
4. **App 图标问题**：如果觉得图标太丑（版权问题，AI自己画的），请自行绘制更换图标，Android 端甚至不需要重新编译，一些手机可以自定义App 图标。

👉 完整图文步骤、常见问题与 3DS 存档导入教程请看 **[玩家资源构建与安装指南](docs/guide/player-guide.md)**。

---

## 扩展与自定义

- **AI 陪伴**：标题「通信」进入独立面对面房间，可按存档授权借用 L TALK 的文字模型。AI 设置统一放在游戏主页的「选项」→「AI 陪伴」。同档同一恋人的 L TALK、视频、语音、AI LOVE PLUS 和约会聊天按授权共享对话原文、历史轮数和上下文预算。可另外开启长期记忆和自主思考。她能在约会时提起心愿、建议用餐或下一站，也能在通话和见面时配合当前姿势做动作。详见 [AI 女友指南](docs/guide/ai-girlfriend-demo.md)。

- **高清重绘资源**：游戏支持加载高清重绘资源，仓库内置了配套的 Studio 工具，可在本地配合 AI 或手绘自行重绘素材（详见 [Studio 说明](docs/guide/redraw-studio-guide.md)）。
- **文本与汉化补丁**：支持标准 LayeredFS 补丁（`.zip` 或文件夹），在资源构建器中选择即可覆盖（目前仅测试过 [YuriYuriLove/NLPPCHN](https://github.com/YuriYuriLove/NLPPCHN) 汉化补丁）。
- **自定义界面与字体**：支持在设置中自由切换界面/剧情字体（遵循 SIL OFL 1.1 开源字体规范）；扩展界面请统一复用 **[公共 UI 组件库](docs/guide/ui-components.md)**。

---

## 参与开发

我建立了一个 QQ 群用来沟通交流开发相关：534325660，有兴趣的可以加进来，主要讨论，新版本，新特性，优化，bug 等偏重于开发相关的内容。
另外 PR 我会比较认真审查，我工作较忙，PR 合并可能会慢，而且游戏很复杂，每次 PR 都需要简单测试下，不会非常快，感谢理解。

项目基于 **Unity `2022.3.62f3c1`**、**Python 3.10+** 与 **CMake（C / C++17）**，支持 macOS 与 Windows 开发，并深度适配 AI Coding Agent 协作（内置 `AGENTS.md` 工程约束、自动化冒烟测试与应用内调试模式，可直接配合 Codex、Claude Code、Antigravity、Cursor 等工具开发调试）。

按需查阅对应文档即可上手：

| 文档 | 内容速览 |
| --- | --- |
| **[开发者指南](docs/guide/developer-guide.md)** | macOS / Windows 环境配置、本地资源准备、原生插件编译、资源重建与 Resource Builder 发版、Release 打包签名、调试模式与 PR 规范 |
| **[公共 UI 组件库](docs/guide/ui-components.md)** | 按钮、菜单行、编号选择框、11 种窗口面板、对话框与转场过渡规范（新建或修改 UI 必读） |
| **[`tools/` 工具与脚本说明](docs/guide/tools-reference.md)** | 资源构建、离线同步、音频、3D 模型/动画与校验脚本全览 |
| **[系统架构总览](docs/architecture/overview.md)** | 运行时分层、SBIN2 脚本虚拟机、资源加载与存档体系 |
| **[贡献指南（CONTRIBUTING.md）](CONTRIBUTING.md)** / **[AGENTS.md](AGENTS.md)** | 版权与安全红线、分支与提交规范、Bug 提报与 AI 协作约定 |

---

备注：本人工作繁忙，业余时间非常非常稀少，也许非常难管理本项目，也欢迎大家 fork 或来联系我索取管理权。


## 已知问题

与客户端内 **「设置 → 关于 → 已知问题」** 同步维护，完整列表见 [`docs/known-issues.txt`](docs/known-issues.txt)：

1. **语音与摄像头识别**：依赖 3DS 麦克风与双摄识别的环节暂以触屏选项或跳过方式兼容。
2. **联机与擦肩通信**：本地擦肩（StreetPass）和红外／无线通信暂未移植，标题「通信」用作 AI 女友 Demo 的入口。
3. **次要小游戏与外围模式**：部分独立小游戏与外围展示模式仍在逐步补齐。
4. **各类演出 bug**：包含桌子/食物相关的不少 3D 场景，本身就是为 3DS 小屏设计，拉伸到大屏 + 背景重绘后，问题更多。
5. **移动端适配低**：本人只有 3 台手机，无法测试适配各种异形屏幕，各种手机系统。
6. **性能问题糟糕**：纯 Vibe Coding 项目，外加本人无 Unity 编程经验，导致整体性能堪忧。
7. **项目失控**：纯 Vibe Coding 项目，屎山累积的有点太高，有点快失控了，需要社区救我。

遇到新问题欢迎前往 **[GitHub Issues](https://github.com/dongxuan/nlpp-mobile/issues/new?template=bug_report.yml)** 反馈，也可在客户端 **「设置 → 关于 → 反馈」** 一键复制脱敏日志后提交。

---

## 赞助 Token

本项目完全由我一个人在人生的喘息时间内开发，消耗了大量精力与 **AI Token 费用**。
对于项目的时间投入，我有可能也支持不了多久了，感谢大家的赞助打赏。

- 全部源码与工具**永久免费开源**。
- 如果 **nlpp-mobile** 让你在手机上重温了当年的感动，或者代码与工具对你有帮助，欢迎自愿给我的Agent 一点 Token
- *声明：捐赠完全出于自愿，仅用于支持开源，让 AI维护项目，不构成商业交易，亦不提供任何受版权保护的游戏素材或镜像。*

<table align="center">
  <tr>
    <td align="center" width="240">
      <img src="docs/assets/sponsor/wechat.png" alt="微信支付赞助二维码" width="200" /><br />
      <b>微信支付（WeChat Pay）</b>
    </td>
    <td align="center" width="240">
      <img src="docs/assets/sponsor/alipay.png" alt="支付宝赞助二维码" width="200" /><br />
      <b>支付宝（Alipay）</b>
    </td>
  </tr>
</table>

---

## 致谢与协议

- 感谢 `yseternal`、`codex`、`antigravity` 、`deepseek harness` 以及所有在 Issues 和 PR 中协助反馈的社区伙伴。
- 感谢 [YuriYuriLove/NLPPCHN](https://github.com/YuriYuriLove/NLPPCHN) 汉化项目。
- 感谢 biex 开发的 [小白X（LittleWhiteBox）](https://github.com/RT15548/LittleWhiteBox)。AI 陪伴的长期记忆设计借鉴了其中「剧情总结」整理往事、按话题召回的思路。
- 原创代码遵循 **[MIT License](LICENSE)** 开源；第三方库与字体许可详见 [`licenses/README.md`](licenses/README.md) 与 [`licenses/THIRD_PARTY_LICENSES.txt`](licenses/THIRD_PARTY_LICENSES.txt)。
