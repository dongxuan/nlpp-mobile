# 文档索引

本目录收录面向玩家、构建者与开源贡献者的常青文档，按读者角色分为三类：

- [`guide/`](guide/)：安装、构建、离线资源重建、高清重绘、UI 组件与开发配置指南
- [`architecture/`](architecture/)：系统架构总览、3DS 原版存档二进制格式与脚本指令参考
- [`reference/`](reference/)：补充游戏机制与原版数据参考资料

问题反馈与跟踪使用 [GitHub Issues](https://github.com/dongxuan/nlpp-mobile/issues)，提交方式见 [Bug 报告与跟踪](../CONTRIBUTING.md#5-bug-报告与跟踪)。

---

## 一、使用与开发指南（`guide/`）

| 文档 | 说明 |
| --- | --- |
| [玩家离线资源构建与安装指南](guide/player-guide.md) | 玩家端使用 Mac / Windows 图形化资源构建器（`NLPPResourceBuilder`）生成 `.lpk`、导入 3DS 原版存档及重绘入口的完整步骤 |
| [玩家资源重建与迁移原理](guide/player-resource-rebuild.md) | 纯 Python 离线资源重建管线的分层设计、资源归属与边界说明 |
| [离线发行与资源同步指南](guide/offline-release-guide.md) | 开发机 Unity 分包组织、Vorbis 语音构建及 Android 真机增量同步工作流 |
| [开发者指南](guide/developer-guide.md) | macOS / Windows 环境配置、资源准备、Release 编译签名、游戏内调试模式与 PR 规范 |
| [`tools/` 工具与脚本说明](guide/tools-reference.md) | `tools/` 目录下全部构建、解包、解析、审计与预览工具脚本索引 |
| [Redraw Studio 高清重绘指南](guide/redraw-studio-guide.md) | 本地高清重绘工作台（AI 辅助 / 手绘导入、网页审阅、规格校验与 `extra.lpk` 打包）使用说明 |
| [HarmonyOS 开发与折叠屏验证](guide/openharmony.md) | OpenHarmony ARM64 插件、工程导出、Mate X7 折叠屏检查清单 |
| [HarmonyOS 0.1.0 PR 说明](guide/openharmony-pr.md) | 变更范围、验证结果与待复测场景 |
| [公共 UI 组件库](guide/ui-components.md) | 可复用按钮、弹窗、菜单行与窗口样式规范（新建或修改游戏 UI 必读） |

---

## 二、架构与原版格式参考（`architecture/`）

| 文档 | 说明 |
| --- | --- |
| [系统架构总览](architecture/overview.md) | 运行时分层、脚本虚拟机、原生插件与零 Bundle 离线重建管线全景图 |
| [3DS 原版存档格式](architecture/original-3ds-save-format.md) | 3DS 主档（25 段槽位布局）与 SD 扩展数据（ExtData）二进制结构及 Unity 只读导入映射边界 |
| [SOB2 脚本指令参考](architecture/sob2info.md) | 原版脚本对象表与原生函数枚举（`FUNCLIST`）参考 |

---

## 三、补充参考资料（`reference/`）

- [互动与亲吻说明](reference/kiss.md)
- [原版兑换码效果映射表](reference/原版兑换码效果映射.xlsx)
- [当前已知问题与限制](known-issues.txt)（应用内「设置 → 关于 → 已知问题」直接读取此文档）

---

## 四、其他模块文档

- [第三方开源库与字体许可清单](../licenses/README.md)（[`THIRD_PARTY_LICENSES.txt`](../licenses/THIRD_PARTY_LICENSES.txt)）
- [ScenarioRuntime 脚本虚拟机运行时](../Assets/LovePlusRuntime/README.md)
- [原生 Vorbis 语音解码器](../runtime/audio/README.md)
- [原生 C++17 动画求值核心](../runtime/native/README.md)
- [NLPP Resource Builder 图形化离线资源构建器](../tools/resource_builder/README.md)
- [Redraw Studio 高清重绘工作台](../tools/redraw-studio/README.md)
- [BCLYT 只读网页预览器](../tools/bclyt-preview/README.md)
- [原版 ROMFS 资源浏览器](../tools/original-ui-resources/README.md)
