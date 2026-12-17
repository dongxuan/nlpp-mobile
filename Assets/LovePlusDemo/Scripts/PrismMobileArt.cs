using System;
using System.Globalization;
using System.IO;
using LovePlus.Content;
using UnityEngine;

namespace LovePlus.Demo.Experiments
{
    internal sealed class PrismMobileArt : IDisposable
    {
        readonly LovePlusResources.Supplement resources;
        readonly string root;
        internal bool AllowFallback => !string.IsNullOrEmpty(root);
        public PrismMobileArt(string path, bool importing)
        {
            root=importing ? null : LovePlusResources.ActiveRomDirectoryPath;
            if (!File.Exists(path)) return;
            try { resources=new LovePlusResources.Supplement(path); }
            catch (Exception ex) when (!importing && (ex is IOException || ex is InvalidDataException))
            { Debug.LogWarning(ex.Message); }
        }

        long pixels;
        static uint ReadDimension(byte[] data,int offset) =>
            ((uint)data[offset]<<24) | ((uint)data[offset+1]<<16) | ((uint)data[offset+2]<<8) | data[offset+3];

        // Reject oversized images before asking Unity to allocate GPU memory.
        public Texture2D LoadTexture(int group, int id)
        {
            if (id < 0 || id > 999) throw new ArgumentOutOfRangeException(nameof(id));
            string key=GroupPath(group)+id.ToString("D3",CultureInfo.InvariantCulture);
            byte[] bytes=null;
            if (!string.IsNullOrEmpty(root))
            {
                try { bytes=LovePlusInventoryPanelUi.ReadPicture(root,"Package_"+key+".l2mgtex.png"); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            bytes ??= resources?.LoadBytes(key+".png");
            if (bytes == null) return null;

            if(bytes.Length<33 || bytes[0]!=137 || bytes[1]!=80 || bytes[2]!=78 || bytes[3]!=71 ||
                bytes[12]!=73 || bytes[13]!=72 || bytes[14]!=68 || bytes[15]!=82)
                throw new InvalidDataException("Invalid PNG header");
            uint width=ReadDimension(bytes,16), height=ReadDimension(bytes,20);
            if(width==0 || height==0 || width>2048 || height>2048 || (pixels+=(long)width*height)>32000000)
                throw new InvalidDataException("Texture budget exceeded");

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            try
            {
                if (!texture.LoadImage(bytes, markNonReadable: group!=94 || id!=4))
                    throw new InvalidDataException("Invalid PNG in the texture archive.");
                return texture;
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
                else UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
        }

        public byte[] LoadLayout(int group,string name)
        {
            if (!string.IsNullOrEmpty(root))
            {
                var file=new FileInfo(Path.Combine(root,"ui/minigames/Package_"+GroupPath(group)+name+".l2rg"));
                if (file.Exists && file.Length>0 && file.Length<=1024*1024)
                    return File.ReadAllBytes(file.FullName);
            }
            return resources?.LoadBytes(GroupPath(group)+"layout.l2rg");
        }

        private static string GroupPath(int group)
        {
            if (group < 0 || group > 99999) throw new ArgumentOutOfRangeException(nameof(group));
            return group.ToString("D5", CultureInfo.InvariantCulture) + "/";
        }

        public void Dispose() => resources?.Dispose();
    }
}
