using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vtcong.AssetBrowser.Editor
{
    // nhập file zip tải từ kenney.nl
    internal static class KenneyImporter
    {
        public const string Site = "https://kenney.nl/assets";

        // chỉ nhập loại file này, không bao giờ nhập script hay DLL
        private static readonly HashSet<string> Allowed = new HashSet<string>
        {
            ".png", ".jpg", ".jpeg", ".tga", ".ogg", ".wav", ".mp3", ".ttf", ".otf", ".txt", ".xml", ".fbx", ".obj", ".mtl",
        };

        // giải nén vào Assets/_AssetBrowser/Kenney, trả về thư mục đã nhập
        public static Object Import(string zip, bool sprites, bool pixelArt)
        {
            var name = AssetInstaller.Safe(Path.GetFileNameWithoutExtension(zip)).Replace("kenney_", "");
            var folder = $"{AssetInstaller.Root}/Kenney/{name}";
            var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            var images = new List<string>();

            using (var archive = ZipFile.OpenRead(zip))
            {
                var entries = archive.Entries.Where(e => Allowed.Contains(Path.GetExtension(e.Name).ToLowerInvariant())).ToList();
                if (entries.Count == 0) throw new InvalidOperationException("File zip không có ảnh, âm thanh, font hay model nào.");
                bool hasFbx = entries.Any(e => e.Name.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase));
                foreach (var entry in entries)
                {
                    var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                    if (hasFbx && (extension == ".obj" || extension == ".mtl")) continue;
                    var target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("File zip có đường dẫn không hợp lệ: " + entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                    if (extension == ".png") images.Add(folder + "/" + target.Substring(root.Length).Replace('\\', '/'));
                }
            }
            AssetDatabase.Refresh();
            if (sprites) SetSprites(images, pixelArt);
            AssetCredits.Add(name, "Kenney", "Kenney", Site);
            return AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
        }

        // đổi ảnh sang Sprite, pixel art thì dùng Point và không nén
        private static void SetSprites(List<string> images, bool pixelArt)
        {
            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (var path in images)
                {
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.mipmapEnabled = false;
                    if (pixelArt)
                    {
                        importer.filterMode = FilterMode.Point;
                        importer.textureCompression = TextureImporterCompression.Uncompressed;
                    }
                    importer.SaveAndReimport();
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }
    }
}
