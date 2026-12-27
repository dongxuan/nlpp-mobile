using System;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusCompanionPanel
    {
        static readonly string[] SpeechProtocols = { "openai-speech", "volcengine-http-pcm", "tencent-mps" };
        static readonly string[] VoiceNames = { "爱花", "凛子", "宁宁" };
        LovePlusSpeechProfile speechDraft;
        CancellationTokenSource previewRequest;
        AudioSource previewSource;
        bool speechExists;
        const string VoiceNotice = "未测试，效果未知";
        const string TrialText = "こんにちは。今日はどんな一日だった？";

        void OpenSpeech()
        {
            bool failed = false;
            try { speechDraft = LovePlusSpeechProfile.Read(); }
            catch (Exception) { failed = true; speechDraft = null; }
            speechExists = failed || speechDraft != null;
            speechDraft ??= new LovePlusSpeechProfile();
            SpeechForm();
            if (failed) status.text = "无法读取旧配置。重新填写并保存将覆盖它。";
        }

        void ChangeVoice(Action edit)
        {
            var position = body.anchoredPosition;
            edit();
            SpeechForm();
            position.y = Mathf.Clamp(position.y, 0, Mathf.Max(0, y - scroll.viewport.rect.height));
            body.anchoredPosition = position;
        }

        void SpeechForm()
        {
            StopSpeechPreview();
            var profile = speechDraft;
            var v = profile.voice;
            Begin(Page.Speech, "语音服务", "保存语音设置", "本页单独保存。返回将放弃本页修改。");
            Row(VoiceNotice, Rose, 11, Color.white);
            Switch("启用日语配音服务", v.enabled, () => ChangeVoice(() => v.enabled = !v.enabled));
            Row("本机各档共用。爱相随还需开启本档的「日语配音」。仅试听时可以保持关闭。", Muted);
            GroupTitle("配音服务商");
            var providers = new[] { "OpenAI 兼容", "火山引擎", "腾讯云" };
            LovePlusSettingRow.Group(SettingLine("Speech provider"), font, "服务商", providers, 0, 0, Inner,
                Array.IndexOf(SpeechProtocols, v.protocol), index =>
                {
                    if (v.protocol == SpeechProtocols[index]) return;
                    ChangeVoice(() => profile.voice = new LovePlusAiSpeechSettings {
                        enabled = v.enabled, protocol = SpeechProtocols[index], speed = v.speed, semitones = v.semitones });
                    status.text = "服务已切换，请重新填写地址、凭据和音色。";
                });
            bool tencent = v.protocol == "tencent-mps";
            bool openAi = v.protocol == "openai-speech";
            string example = tencent ? "https://mps.tencentcloudapi.com" :
                openAi ? "https://…/v1/audio/speech" : "填写完整的 HTTPS 合成接口地址";
            var endpoint = SettingField(tencent ? "MPS 服务根地址" : "合成接口 · 填完整路径", example, v.endpoint, paste:true);
            InputField token = null, id = null;
            if (tencent)
            {
                id = SpeechField("SecretId", v.secret_id, s => v.secret_id = s, true);
                token = SpeechField("临时 Token · 可留空", v.session_token, s => v.session_token = s, true);
            }
            var credential = SpeechField(tencent ? "SecretKey" : "API Key", tencent ? v.secret_key : v.api_key,
                s => { if (tencent) v.secret_key = s; else v.api_key = s; }, true);
            endpoint.onValueChanged.AddListener(value =>
            {
                if (string.Equals(value.Trim(), v.endpoint ?? "", StringComparison.Ordinal)) return;
                StopSpeechPreview();
                v.endpoint = value.Trim();
                credential.text = "";
                if (id != null) id.text = "";
                if (token != null) token.text = "";
                status.text = "接口地址变更后，请重新填写配音凭据。";
            });
            if (tencent)
            {
                SpeechField("引擎", v.engine, s => v.engine = s);
                SpeechField("语言 · 可留空", v.language, s => v.language = s);
            }
            if (openAi || tencent) SpeechField(tencent ? "配音模型 · 可留空" : "配音模型", v.model, s => v.model = s);
            else SpeechField("资源 ID", v.resource_id, s => v.resource_id = s);

            GroupTitle("角色音色");
            Row("填写服务商提供的音色 ID。至少填一个，未填写的角色只显示文字。", Muted);
            for (int i = 0; i < VoiceNames.Length; i++)
            {
                int index = i;
                SpeechField(VoiceNames[i] + " · 音色 ID", v.voice_ids[i], s => v.voice_ids[index] = s);
            }

            GroupTitle("本机调音");
            Selector("语速", new[]{"慢", "原速", "快"}, v.speed < 1 ? 0 : v.speed > 1 ? 2 : 1,
                i => { StopSpeechPreview(); v.speed = new[]{.85f, 1f, 1.15f}[i]; });
            Selector("音调", new[]{"低", "原调", "高"}, v.semitones < 0 ? 0 : v.semitones > 0 ? 2 : 1,
                i => { StopSpeechPreview(); v.semitones = (i - 1) * 2; });
            GroupTitle("试听");
            Row("只发送固定日语短句，不发送聊天记录。试听会联网，可能产生费用。", Muted);
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                ButtonAt(body, VoiceNames[i], i * 74, y, 71, 30, () => PreviewSpeech(index), true);
            }
            y += 35;
            Link("停止试听", () => { StopSpeechPreview(); status.text = "已停止试听。"; });

            GroupTitle("其他配音场景");
            Row("开启后，相应场景里的日语台词会发给配音服务。不会自动开启麦克风。", Muted);
            Switch("标题通信", profile.title, () => ChangeVoice(() => profile.title = !profile.title));
            Switch("约会互动", profile.date, () => ChangeVoice(() => profile.date = !profile.date));
            GroupTitle("腾讯云语音识别 · 可选");
            Row("只听配音无需填写。语音通话和视频语音还需识别凭据与本档授权。按住说话时录音会发送到腾讯云。", Muted);
            SpeechField("识别 SecretId", profile.asrId, s => profile.asrId = s, true);
            SpeechField("识别 SecretKey", profile.asrKey, s => profile.asrKey = s, true);
#if UNITY_ANDROID && !UNITY_EDITOR
            Row("语音设置在本机加密保存，和对话密钥分开，不随存档导出。", Muted);
#else
            Row("此平台的语音设置仅在本次运行有效。", Muted);
#endif
            if (speechExists) Link("清除本机语音设置", () =>
            {
                StopSpeechPreview();
                Begin(Page.ClearSpeech, "清除语音设置", "确认清除");
                Row("将删除本页面保存的配音、音色和识别凭据。聊天密钥和游戏存档不受影响。若另有私有配置文件，将恢复使用其中的设置。", Rose);
            });
        }

        InputField SpeechField(string caption, string value, Action<string> set, bool masked = false)
        {
            var field = SettingField(caption, masked ? "输入或粘贴凭据" : "输入或粘贴", value ?? "", masked, true);
            field.onValueChanged.AddListener(s => { StopSpeechPreview(); set(s.Trim()); });
            return field;
        }

        void SaveSpeech()
        {
            var error = speechDraft.Error();
            if (error != null) { status.text = error; return; }
            try { LovePlusSpeechProfile.Save(speechDraft); }
            catch (Exception) { status.text = "保存失败，请检查本机安全存储。"; return; }
            LeaveSpeech();
            status.text = "语音设置已保存。" + VoiceNotice + "。";
        }

        void ClearSpeech()
        {
            try { LovePlusSpeechProfile.Save(null); }
            catch (Exception) { status.text = "未能清除，请检查本机存储。"; return; }
            LeaveSpeech();
            status.text = "已清除本机语音设置。";
        }

        void LeaveSpeech()
        {
            StopSpeechPreview();
            speechDraft = null;
            Options();
        }

        async void PreviewSpeech(int index)
        {
            StopSpeechPreview();
            var error = speechDraft.Error(index);
            if (error != null) { status.text = error; return; }
            using var request = previewRequest = new CancellationTokenSource();
            try
            {
                status.text = "正在合成" + VoiceNames[index] + "的试听语音……";
                var voice = JsonConvert.DeserializeObject<LovePlusAiSpeechSettings>(JsonConvert.SerializeObject(speechDraft.voice));
                voice.enabled = true;
                var services = new LovePlusAiServices(new LovePlusAiSettings { speech = voice });
                var audio = await services.SynthesizeAsync(index, TrialText, request.Token);
                if (previewRequest != request || request.IsCancellationRequested) return;
                previewSource ??= gameObject.AddComponent<AudioSource>();
                previewSource.playOnAwake = false;
                var clip = AudioClip.Create("Voice preview", audio.Samples.Length / audio.Channels, audio.Channels, audio.SampleRate, false);
                previewSource.clip = clip;
                if (!clip.SetData(audio.Samples, 0)) throw new FormatException();
                previewSource.Play();
                status.text = VoiceNames[index] + " · 试听音频已返回。";
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (previewRequest == request) status.text = "试听失败，请核对接口、凭据、音色和音频格式。";
            }
            finally { if (previewRequest == request) previewRequest = null; }
        }

        void StopSpeechPreview()
        {
            var previous = previewRequest;
            previewRequest = null;
            previous?.Cancel();
            if (previewSource == null || previewSource.clip == null) return;
            previewSource.Stop();
            var clip = previewSource.clip;
            previewSource.clip = null;
            Destroy(clip);
        }
    }
}
