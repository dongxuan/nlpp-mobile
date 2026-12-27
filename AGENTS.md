# AGENTS.md — 开发与 AI 协作指南

本文件为参与本项目的开发者与 AI Agent 提供简明、高约束的工程上下文。详细规范与子系统文档请按需查阅 [`docs/README.md`](docs/README.md)，不要把阶段调试日记追加回本文件。

---

## 1. 项目定位

- **目标**：3DS《New Love Plus+》的 Unity 移动端开源重实现。
- **平台**：主平台为 **Android 竖屏（ARM64 / IL2CPP）**；**iOS** 共用游戏逻辑，通过独立平台桥接与资源分包适配（支持范围以 [`docs/guide/developer-guide.md`](docs/guide/developer-guide.md) 为准）。
- **Unity 版本**：以 [`ProjectSettings/ProjectVersion.txt`](ProjectSettings/ProjectVersion.txt) 为准（当前为 `2022.3.62f3c1`）。
- **历史命名提示**：`LovePlusDemo`、`StoryMode` 等目录名沿用自早期原型，实际承载完整的朋友模式、恋人模式、回想模式、日程、邮件、约会、互动、图库与地图逻辑；检索功能时请按符号名（`LovePlusFriend*`、`LovePlusLover*`、`LovePlusSchedule*` 等）定位，勿按目录名臆测。
- **AI 房间与 L TALK**：从游戏主页「选项」→「AI 陪伴」配置本机共用的「模型与连接」。短信、通话、LOVE PLUS 和约会互动的授权按存档和角色设置，陪伴记录保存在本机。获准的入口共用 LovePlusCompanionContext 按时间合并的整轮对话原文与预算，跨入口测试需覆盖重开、历史分页和撤销分享。长期记忆按当前存档、恋人和房间单独授权，只有可追溯到已授权原文的有效摘要才能替换旧轮次。自主思考按档另行授权，仅在实时自宅空闲时更新。约会提议保留原菜单与玩家选择，按实际到访和点单记录结果。相关变更运行 LovePlusContinuousSelfSmoke、LovePlusPromiseMarkersSmoke 和 LovePlusDialogueMotionSmoke。修改回忆检索后运行 LovePlusCompanionSmoke，验证服务失败、跨场景、原文保留和来源删除。标题「通信」使用独立房间和存档快照，可按档授权借用 L TALK 的文字模型，独立房间配置优先。详见 [AI 女友指南](docs/guide/ai-girlfriend-demo.md)。

---

## 2. 不可违背的合规与安全红线

1. **零原版版权素材入仓**：严禁将 3DS ROM（`.3ds`/`.cci`/`.cia`）、`code.bin`、原版提取图像/音频/模型/剧本、官方说明书、商业字体、汉化补丁或对原版 CG/背景的高清重绘成品提交到 Git。
2. **严禁提交秘密与个人路径**：不得提交签名密钥（`.keystore`/`.jks`/`.p12`/`.key`）、`.env`、`config.local.json`、`ai-demo.local.json`，也不得在代码、测试或文档中写入本机绝对路径（如 `/Users/<name>/...`）。
3. **第三方许可合规**：新增库或字体前必须核验与 MIT / SIL OFL 1.1 的兼容性，并同步更新 [`licenses/THIRD_PARTY_LICENSES.txt`](licenses/THIRD_PARTY_LICENSES.txt)。

---

## 3. 目录职责与修改边界

| 路径 | 职责与注意事项 |
| --- | --- |
| `Assets/LovePlusDemo/Scenes/LovePlusDemo.unity` | 已纳入版本控制的主场景；日常直接打开，不要求先重建场景 |
| `Assets/LovePlusDemo/Scripts/` | 游戏入口（`LovePlusDemoBootstrap*.cs`）、单屏 UI、表现与控制器 |
| `Assets/LovePlusRuntime/Runtime/` | 脚本虚拟机（`ScenarioRuntime`）、原版指令注册表、资源加载（`LovePlusResources`）、音频/动画契约 |
| `Assets/LovePlusRuntime/Runtime/StoryMode/` | 朋友/恋人/回想状态机、日程、邮件、约会、互动、6 槽位 JSON 存档与 3DS 存档导入器 |
| `Assets/LovePlusDemo/Editor/`、`Assets/LovePlusRuntime/Editor/` | Unity 构建入口与 `*SmokeTest.cs` 冒烟测试 |
| `Assets/Plugins/` | 平台桥接源码与原生插件 `.meta`（生成的 `.so`/`.dylib`/`.a` 不入仓） |
| `Packages/com.unity.cloud.gltfast/` | 包含本项目定制补丁（见包内 `LOVEPLUS_PATCHES.md`），**不可当作缓存删除** |
| `runtime/audio/`、`runtime/native/` | 原生 C Vorbis 解码器与 C++17 动画求值核心源码 |
| `tools/`、`tests/` | Python 重建/构建/预览工具及回归测试 |
| `docs/` | 公开常青文档分为 `guide/`、`architecture/`、`reference/` 三类（本地忽略的内部归档放于 `docs/others/`，不入仓） |
| `Builds/` | **唯一**的本地构建与临时输出根目录（全目录可随时删除重来，禁止再建 `build/`） |
| `resource/`、`unity-assets/`、`extracted/`、`game/` | 本地开发素材与提取输入；编辑或迁移前务必确认其 Git 边界，不随意删除未纳入 Git 的本地素材 |

---

## 4. 核心工程约束

- **开源分支协作规范（强制）**：
  1. **双长期分支定位（`main` 发版、`develop` 集成）**：`main` 为受保护的稳定发布分支，仅用于发版与打 tag，**禁止直接向 `main` 提交或提日常 PR**；`develop` 为日常开发与社区 PR 集成分支，所有功能、Bug 修复、优化与文档改动须先合入 `develop`，验收稳定后再统一从 `develop` 合并至 `main` 发版。
  2. **建分支与命名规范**：无论人工开发还是 AI 协作，开始任何代码或文档改动前必须基于最新 `origin/develop` 创建单一职责工作分支（禁止直接在 `main` 或 `develop` 上修改提交），按变更性质命名：`feat/<topic>`（新功能/系统还原）、`fix/<topic>`（缺陷修复/原版对齐）、`perf/<topic>`（渲染/音频/内存等性能优化）、`refactor/<topic>`（无行为变更重构）、`docs/<topic>`（文档修订）、`chore/<topic>`（构建/依赖/合规维护）；仅紧急线上热修可基于 `origin/main` 创建 `hotfix/<topic>`，修复后须同步合回 `develop`。
  3. **单分支单主题与生命周期**：禁止将无关特性混入同一分支；多任务并行时可在仓库目录外使用 `git worktree` 隔离工作区。完成对应级别测试验证后通过 Pull Request 合入 `develop`，合并后及时清理临时分支。
- **遵循原版规则，拒绝硬编码修补**：角色服饰、发型、表情、动作、背景变体与脚本流程应以原版脚本与查表契约为依据，避免按特定场景名或角色名写死特判。
- **统一资源加载路径**：所有运行时资源必须通过 `LovePlusResources` 按逻辑 ID 访问，不要把大批量资源塞回 `Assets/Resources/`，也不要在运行时硬编码开发机路径。
- **维护 Unity `.meta` 一致性**：新增、移动或重命名 Unity 脚本与资源时同步维护 `.meta`，确保每个资源仅有一个导入路径，避免 GUID 冲突；严禁通过删除 `.meta` 修引用。
- **严格区分验证级别**：代码实现、Editor 冒烟测试、Python 单元测试与真机实测必须分别如实记录，不得互相替代；缺少本地素材导致的测试跳过不等于验证通过。
- **Android 交付构建默认 Release**：用于真机验收的 APK 默认使用 `release`（`OptimizeSpeed` + Release C++），除非明确要求才构建开发/快速包。
- **Android 画质与存档迁移**：构建后检查生成的启动 Activity 为 `dev.loveplus.content.GraphicsActivity`，并核对包名、版本和签名。修改本地 ZIP 迁移时运行 `LovePlusLocalBackupSmoke.Run`，用临时存档验证整目录替换和回滚。此流程独立于 3DS 的空槽导入。
- **存档与 3DS 导入边界**：Unity 故事档位统一使用 `LovePlusJsonSaveStore.StorySlotCount`（当前 6 槽 `save01..save06`）；原版 3DS Save/ExtData 全程只读，仅导入至空闲槽位并按槽隔离个人媒体目录（`<slot>.3ds`）。
- **构建与临时目录唯一规范（强制）**：
  1. **只允许使用 `Builds/`，严禁在仓库根目录新建或写入 `build/`**（包括脚本、冒烟测试、日志与临时缓存）。
  2. **`Builds/` 内所有内容必须可随时整目录删除重来（`rm -rf Builds` 无任何不可逆数据损失）**：严禁将个人真机存档备份、签名密钥、原始素材或永久归档资料放入 `Builds/`（此类数据必须保存在仓库之外）。
  3. 统一子目录约定，禁止在 `Builds/` 根目录随意平铺大量带日期的临时目录：
     - `Builds/compiled/<platform>/`：Unity 编译生成的 AssetBundles 与 `unity-index.json`
     - `Builds/audio-native/`：原生 Vorbis 音频插件编译缓存
     - `Builds/Release/`、`Builds/iOS/`、`Builds/PlayerDist/`：各平台构建交付产物
     - `Builds/tmp/`：临时日志、测试截图与调试输出（优先使用系统 `/tmp`，写入 `Builds/tmp/` 的调试产物任务结束后应及时清理）

---

## 5. 常用命令

```sh
# 仓库边界与离线打包核心测试
python3 -m unittest tests.test_repository_handoff tests.test_offline_release -v

# 运行全部保留的 Python 单元测试
python3 -m unittest discover -s tests -p 'test_*.py'

# 构建原生 Vorbis 音频插件（macOS + Android ARM64）
python3 -m tools.LovePlusBuildVorbis

# 只读检查原版 .bclyt 布局（本地存在素材时）
python3 -m tools.LovePlusBclytPreview --open
```

---

## 6. 查阅文档优先级

1. 先检查 `git status` 与当前分支，保留已有未提交工作；若当前位于 `main` 或 `develop`，须先基于最新 `origin/develop` 切出符合命名规范的独立工作分支再开始修改。
2. 按任务进入 [`docs/README.md`](docs/README.md) 查阅对应文档：
   - 离线重建与打包：[`docs/guide/player-resource-rebuild.md`](docs/guide/player-resource-rebuild.md)、[`docs/guide/offline-release-guide.md`](docs/guide/offline-release-guide.md)
   - 架构与原版格式：[`docs/architecture/overview.md`](docs/architecture/overview.md)、[`docs/architecture/original-3ds-save-format.md`](docs/architecture/original-3ds-save-format.md)
   - 公共 UI 组件：[`docs/guide/ui-components.md`](docs/guide/ui-components.md)
3. 涉及目录结构、公共契约或构建流程改动时，同步更新 [`README.md`](README.md)、本文件与对应 `docs/` 文档。
4. Bug 使用 [GitHub Issues](https://github.com/dongxuan/nlpp-mobile/issues) 跟踪，先查重，再登记或补充已有 Issue。具体流程见 [Bug 报告与跟踪](CONTRIBUTING.md#5-bug-报告与跟踪)。
