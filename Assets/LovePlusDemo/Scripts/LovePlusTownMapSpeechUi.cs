using System;
using System.Collections;
using System.Collections.Generic;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Original local white speech presentation and native timed acts; caller owns message selection.</summary>
    public sealed class LovePlusTownMapSpeechUi : MonoBehaviour
    {
        public sealed class Content
        {
            public string Name, Text;
            public bool Announcement;
        }
        public sealed class Balloon
        {
            internal RectTransform Part;
            internal Rect Body;
            internal Func<Content> Next;
            internal Action<bool> Visible;
            internal Text Text;
            internal bool Expanded;
            internal bool Active;
            internal bool Closing;
            internal string Message;
            internal int Revision;
            public Action Focused;
        }
        private readonly List<Balloon> balloons = new List<Balloon>();
        private LovePlusOriginalWebUi original;
        private Balloon expanded;
        private bool automatic;

        internal bool TryExpandedBounds(RectTransform button, out Rect bounds)
        {
            bounds = default;
            if (expanded?.Part == null || expanded.Part.parent != button) return false;
            bounds = expanded.Body;
            return true;
        }

        public void Configure(bool auto)
        {
            automatic = auto;
            original = gameObject.AddComponent<LovePlusOriginalWebUi>();
            original.ConfigureResourceRoot("LovePlusDemo/UI/TownMap/", true);
        }

        public Balloon Add(Transform parent, Font font, int order, Func<Content> next, Action<bool> visible)
        {
            var value = new Balloon { Next = next, Visible = visible };
            value.Part = original.Part("Pts_B_M_Textbox", parent, Vector2.zero);
            value.Part.anchoredPosition = new Vector2(0, -14);
            // Reserve the authored speech panel and tail, not the entire animation canvas.
            var panel = original.Pane(value.Part, "Pic_Textbox01");
            var size = panel.rect.size;
            var height = panel.anchoredPosition.y + size.y * .5f;
            value.Body = new Rect(value.Part.anchoredPosition + new Vector2(-size.x * .5f, 0),
                new Vector2(size.x, height));
            value.Text = original.TextInPane(value.Part, "Tex_Font", "", font, 10, Color.black, TextAnchor.UpperLeft);
            original.SetTexture(value.Part, "Pic_Balloon", "B_M_Textbox_S03");
            original.SetTexture(value.Part, "Pic_Textbox01", "B_M_Textbox03_01");
            original.SetTexture(value.Part, "Pic_Textbox02", "B_M_Textbox03_02");
            balloons.Add(value);
            visible(false);
            StartCoroutine(Cycle(value, 1 + order * 2));
            return value;
        }

        private IEnumerator Cycle(Balloon value, float delay)
        {
            while (isActiveAndEnabled)
            {
                value.Active = false; value.Visible(false);
                yield return new WaitForSecondsRealtime(delay);
                while (expanded != null) yield return null;
                var content = value.Next();
                value.Message = content.Name + "\n" + content.Text;
                value.Text.text = "";
                original.SetTexture(value.Part, "Pic_TB_Obj", content.Announcement ? "B_M_TB_S_Obj24_01" : "B_M_TB_S_Obj01_01");
                value.Active = true; value.Visible(true);
                var player = original.Play(value.Part, "Pts_B_M_Textbox_Tag_Act01");
                while (!player.Finished && !value.Expanded) yield return null;
                if (!value.Expanded) original.Play(value.Part, "Pts_B_M_Textbox_Tag_Act02");
                var elapsed = 0f;
                //58c914/7e0ec8 gives local balloons five seconds; AUTO overrides to500ms.
                var lifetime = automatic ? .5f : 5f;
                while (elapsed < lifetime || value.Expanded)
                {
                    if (expanded == null) elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
                if (automatic)
                {
                    Expand(value);
                    while (value.Expanded) yield return null;
                }
                while (value.Closing) yield return null;
                player = original.Play(value.Part, "Pts_B_M_Textbox_Tag_Act06");
                while (!player.Finished) yield return null;
                delay = 2;
            }
        }

        public void Expand(Balloon value)
        {
            if (expanded == value) { Collapse(); return; }
            Collapse(); expanded = value; value.Expanded = true; value.Revision++;
            value.Focused?.Invoke();
            foreach (var other in balloons) if (other != value) other.Visible(false);
            StartCoroutine(Open(value, value.Revision));
        }
        private IEnumerator Open(Balloon value, int revision)
        {
            var player = original.Play(value.Part, "Pts_B_M_Textbox_Tag_Act07");
            while (expanded == value && value.Revision == revision && !player.Finished) yield return null;
            if (expanded != value || value.Revision != revision) yield break;
            original.Play(value.Part, "Pts_B_M_Textbox_Tag_Act08");
            value.Text.text = "";
            for (var count = 0; count < value.Message.Length; count++)
            {
                if (expanded != value || value.Revision != revision) yield break;
                if (char.IsHighSurrogate(value.Message[count]) && count + 1 < value.Message.Length) count++;
                value.Text.text = value.Message.Substring(0, count + 1);
                yield return new WaitForSecondsRealtime(1f / 60);
            }
            if (!automatic) yield break;
            //Native AUTO expanded text holds three seconds after writing completes.
            yield return new WaitForSecondsRealtime(3);
            if (expanded == value && value.Revision == revision) Collapse();
        }
        public void Collapse()
        {
            if (expanded == null) return;
            var previous = expanded; expanded = null; previous.Expanded = false; previous.Revision++;
            previous.Closing = true;
            StartCoroutine(Close(previous));
            foreach (var other in balloons) other.Visible(other.Active);
        }
        private IEnumerator Close(Balloon value)
        {
            var player = original.Play(value.Part, "Pts_B_M_Textbox_Tag_Act09");
            while (!player.Finished && !value.Expanded) yield return null;
            value.Closing = false;
        }
        public void Dispose()
        {
            StopAllCoroutines();
            foreach (var value in balloons) if (value.Part != null) original.RemovePart(value.Part);
            balloons.Clear(); expanded = null;
            if (original != null) Destroy(original);
            Destroy(this);
        }
    }
}
