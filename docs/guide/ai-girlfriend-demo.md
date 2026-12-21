# AI 女友 Demo

从 Title「通信」进入独立房间。可以和爱花、凛子、宁宁进行文字或按住说话语音对话，显示清爽的单行 LovePlus 风格中文字幕（可随时点击右上角「记录」展开完整对话历史，或点击左上角「沉浸」隐藏全部 UI 纯观赏陪伴）并播放日文语音；镜头全程固定在原版 L+ 对话上半身半身特写，不会在执行动作时跳切到全身远景。房间深度融合原版 L+ 模式的 56 时段每日作息表（`LovePlusLplusTimetable`）与原版季节昼夜背景音乐（`LovePlusLoverHomeBgmResolver`，角色说话或玩家按住录音时 BGM 自动平滑压低）：按现实时间、平日/周末/学校假期与天气自动切换昼夜光照、分时段作息穿搭（上学日当季校服、居家日常私服、夜间居家睡衣）及主动开场问候。支持在对话中或「配置 → 切换地点」中与女友前往 13 处原版高清场景（我的房间、她的房间、喷泉公园、海滨海岸、街角咖啡馆、餐厅卡座、摩天轮游乐园、水族馆广场、樱花神社、商店街、美术馆花园、学校教室、学校天台），自动联动对应场景的 PICA 环境光照并在穿睡衣外出时协调换装；支持手机陀螺仪 3D 微视差与视线追随、番茄钟专注陪伴计时、递进式多段触屏互动（摸头、轻抚头发、戳脸颊、拍肩、牵手）以及还原 3DS 经典的麦克风吹气害羞互动。房间基于玩家状态的独立快照运行，停止、换人及退出会取消当前请求、语音、BGM 和陀螺仪租约，绝不改动正式游戏存档。

## 私有配置

按以下顺序查找 Git 忽略的 `config.local.json`。

1. `LOVEPLUS_AI_CONFIG` 环境变量指定的文件。
2. Unity 的 `Application.persistentDataPath/config.local.json`。
3. Editor 或桌面项目的根目录及 `~/.config/loveplus/config.local.json`。

缺少配置时显示离线固定回复演示。示例中的凭据字段由开发者在本地填写。

```json
{
  "mode": "live",
  "chat": {
    "protocol": "openai-chat-completions",
    "base_url": "https://your-model-service.example/v1",
    "model": "your-model-name",
    "api_key": "",
    "json_output": true,
    "extra_body": {}
  },
  "speech": {
    "enabled": false,
    "protocol": "",
    "endpoint": "",
    "model": "",
    "api_key": "",
    "resource_id": "",
    "voice_ids": ["", "", ""]
  }
}
```

Chat Completions 适配器发送最近 12 轮成功对话，单次输入最多 300 字。模型返回 JSON 字段 `text_zh`、`text_ja`、`expression`、`motion`，以及可选的 `mood`、`mood_intensity`、`secondary_motion`（第 2 句或长语音中段衔接动作）、`memory_note`（提炼值得跨会话记住的玩家偏好或事实，每女友最多保留 16 条）、`scene`（约会/房间地点切换 ID）、`focus_minutes`（1～120 分钟专注陪伴计时）与 `wardrobe`（换装、换发型、换发色及换好后的展示台词与动作）。中文和日文各最多 400 字。服务选项通过 `extra_body` 配置。使用 HTTPS 或本机回环 HTTP，认证值和本地配置留在 Git、APK 与持久化日志之外。

## 语音合成与按住说话 / 吹气互动

语音合成支持 `openai-speech`（自托管三角色日语 GPT-SoVITS 服务或兼容的 24kHz 单声道 s16le PCM 接口）、`volcengine-http-pcm`（配置资源 ID、音色与 Key）以及 `tencent-mps`（TC3 签名和 WAV 数据）。

### 游戏内「语音服务设置（三角色日语 TTS）」

在 Android / 桌面端进入 `通信 → 配置 → 语音服务设置`，无需连接 USB 或手动编辑 `config.local.json`，即可直接在界面内完成配置、连通性验证、试听与保存：

- **预填与密钥保护**：默认模型为 `gpt-sovits-v2proplus-ja-90m`，三角色音色自动映射为 `["manaka", "rinko", "nene"]`；地址支持公网 `https://` 及局域网/私网 `http://`（`192.168/16`、`10/8`、`172.16–31/12`、`100.64/10`、本机回环与 `.local`，公网域名与公网 IP 仍强制 HTTPS）；密钥输入框采用密码掩码，只需粘贴密钥正文（代码自动去重并添加单次 `Bearer` 前缀），禁止跨主机重定向转发授权头。
- **连通性测试与参考音色选择**：「测试连接」依次调用无鉴权 `GET /health`、带鉴权 `GET /voices` 与 `GET /references`，校验模型与三角色音色并拉取各角色可用 `reference_id` 列表（切换角色自动隔离参考 ID）。
- **独立试听、容错加载与热生效**：「试听语音」直接调用 `POST /v1/audio/speech` 合成当前选中角色的日语问候并驱动口型播放（即使尚未配置聊天模型、处于 `offline` 模式也可独立试听）；「保存并生效」采用无损合并写入 `config.local.json`（若 Android FUSE 权限锁死 `config.local.json` 则自动自愈写入应用自有 `config.app.json`，且启动容错加载绝不阻断 3D 房间渲染），完整保留已有 `chat` 与语音识别 `secret_id` / `secret_key` / `session_token` 字段（留空密钥时不覆盖同主机已存密钥，也不会串用其他服务的密钥），保存后即时重建语音服务生效。

```json
{
  "enabled": true,
  "protocol": "openai-speech",
  "endpoint": "https://your-tts-service.example/v1/audio/speech",
  "model": "gpt-sovits-v2proplus-ja-90m",
  "api_key": "",
  "voice_ids": ["manaka", "rinko", "nene"],
  "timeout_seconds": 120
}
```

长回复自动通过 `LovePlusAiLipSyncTrack.SplitJapaneseSentences` 切分为每段不超过 160 字符的自然日语句段（自动过滤纯标点与非法序列），客户端限制最多 **2 个在途合成请求**（首句先播、后句后台预取，遇到 `429` 队列繁忙自动短暂退避并最多重试一次）；仅在 HTTP `200` 且格式校验通过时解码 24kHz 16-bit 小端单声道 PCM（拒绝将 WAV 头或错误文本当作 PCM 播放）。AI 房间独立使用 `LovePlusAiLipSyncTrack` 结合日语朗读文本 `text_ja` 的音拍元音（`あ/い/う/え/お` 对应口型 `1..5`，促音/拨音/双唇音与停顿闭合为 `0`）及实际发声能量包络驱动口型，退出时恢复原版游戏的 `LovePlusVoiceLipSync`，不影响原版剧情语音口型。

输入框左侧提供按住说话「语音」键（`LovePlusAiVoiceInput`）：
- **3DS 麦克风吹气互动**：本地声学湍流检测自动区分宽频气流（对着麦克风轻吹一口气）与人声元音谐波，无需联网即可即时触发角色脸红捂脸/害羞语音反应。
- **按住语音识别**：复用 `speech.secret_id` / `speech.secret_key` 调用腾讯云一句话语音识别（`asr.tencentcloudapi.com` `SentenceRecognition` `16k_zh`）将语音转为文字发送给女友。

腾讯云 MPS 的配置示例（将下段作为 `speech` 的值）。

```json
{
  "enabled": true,
  "protocol": "tencent-mps",
  "endpoint": "https://mps.tencentcloudapi.com",
  "engine": "minimax",
  "model": "speech-2.8-hd",
  "secret_id": "",
  "secret_key": "",
  "session_token": "",
  "voice_ids": ["", "", ""],
  "language": "ja",
  "timeout_seconds": 90,
  "extra_body": {"ExtParam": {"synExt": {"speed": 1.0}}}
}
```

`voice_ids` 对应爱花、凛子、宁宁，空音色使用文字回复。实际 API 凭据仅写入私有配置。[腾讯云协议说明](https://cloud.tencent.com/document/product/862/129150)。

## 表现目录与审阅

客户端目录有 64 个表情预设、1370 个动作选择器，以及按原版分类表导出的零版权衣橱与发型/发色目录（`Assets/Resources/LovePlusAiWardrobeCatalog.json`，由 `tools.LovePlusAiWardrobeExport` 生成）。自然对话与指令动作全部限制在上半身特写安全的动作候选内（26 个对话动作与 6 个特色上半身应答动作），全程保持近景特写镜头而不切远景。表情采用平滑混合与情绪强度分级，说话结束后经过柔和余韵再自然回落；长语音支持中段多拍衔接动作，静默待机时按当前心情触发微动作与眼神微动。可以通过对话自然请求换衣服、换发型、换发色（经平滑转场完成换装展示），轻点/轻抚 3D 角色的头发、脸颊或肩膀触发触屏互动，或输入「点点头」「摇摇头」「捂住脸」「双手合十」、「表情 19」指定表现；配置页支持全量表情、动作、语义服装、发型与发色、L+ 时段情境切换及女友持久记忆的查看与重置。

本地审核流程见 [表情与动作审阅页](../../tools/ai-performance-review/README.md)。视频和个人审核记录使用本机资料。建议通过 `--output` 指向仓库外的专用目录，以便长期保存人工审核。运行时目录由 `tools.LovePlusAiPerformanceExport` 从审核快照导出至 `Assets/Resources/LovePlusAiPerformanceCatalog.json`。目录使用编号、语义标注与时长。

## 验证入口

使用项目指定 Unity 版本和当前开发素材。纯契约验证使用以下命令。

```sh
mkdir -p Builds/tmp
"$UNITY_EDITOR" -batchmode -nographics -projectPath "$PWD" \
  -executeMethod LovePlus.Demo.Editor.LovePlusAiDemoSmokeTest.RunContractsFromCommandLine \
  -logFile "$PWD/Builds/tmp/ai-contracts.log"
```

图形测试入口使用相同命令但省略 `-nographics`，替换执行方法为 `RunUiFromCommandLine`、`RunCloseUpMotionsFromCommandLine` 或 `RunSpeechPlaybackFromCommandLine`。测试自行退出并使用隔离存档及离线配置。真实接口验证入口 `RunLiveTextFromCommandLine` 和 `RunLiveSpeechFromCommandLine` 使用实际私有配置。

Python 工具验证运行 `python3 -m unittest tests.test_ai_performance_review -v`。

本功能从原 AI 女友开发分支迁入 nlpp-mobile。目标工程的验证以迁入之后的实际结果为准。
