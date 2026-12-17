using System.Collections.Generic;
using System.IO;
using System;
using UnityEditor;
using UnityEngine;

namespace LovePlus.Demo.Experiments
{
    internal sealed class PrismDuelWindow : EditorWindow
    {
        [MenuItem("Tools/Experiments/落珠对战")]
        static void Open() => GetWindow<PrismDuelWindow>("落珠对战");

        PrismDuelView view;
        void OnEnable() { view=new PrismDuelView(); view.Attach(this); }
        void OnGUI() => view?.DrawEditor();
        void Update() => view?.Tick();
        void OnLostFocus() => view?.LostFocus();
        void OnDisable() => view?.Dispose();
    }
}
