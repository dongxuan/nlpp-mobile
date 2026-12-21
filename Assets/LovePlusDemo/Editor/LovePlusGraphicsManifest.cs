#if UNITY_EDITOR && UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor.Android;

namespace LovePlus.Demo.Editor
{
    public sealed class LovePlusGraphicsManifest : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 20;
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var file = Path.Combine(path, "src/main/AndroidManifest.xml");
            var document = XDocument.Load(file);
            XNamespace android = "http://schemas.android.com/apk/res/android";
            const string activity = "dev.loveplus.content.GraphicsActivity";
            var application = document.Root.Element("application");
            application.SetAttributeValue(android + "usesCleartextTraffic", "true");
            var player = application.Elements("activity").Single(node =>
                (string)node.Attribute(android + "name") == "com.unity3d.player.UnityPlayerActivity" ||
                (string)node.Attribute(android + "name") == activity);
            player.SetAttributeValue(android + "name", activity);
            document.Save(file);
        }
    }
}
#endif
