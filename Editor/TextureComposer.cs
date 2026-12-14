using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vtcong.AssetBrowser.Editor
{
    // ghép nhiều map xám thành texture đúng kênh mà URP/Lit đọc
    internal static class TextureComposer
    {
        // Mask: R = metallic, G = AO, A = smoothness
        public static bool WriteMask(string output, string arm, string rough, string metal, string ao)
        {
            var armMap = Load(arm);
            var roughMap = Load(rough);
            var metalMap = Load(metal);
            var aoMap = Load(ao);
            return Write(output, new[] { armMap, roughMap, metalMap, aoMap }, (u, v) =>
            {
                var packed = armMap ? armMap.GetPixelBilinear(u, v) : new Color(1f, 0.5f, 0f);
                var metallic = metalMap ? metalMap.GetPixelBilinear(u, v).r : packed.b;
                var occlusion = aoMap ? aoMap.GetPixelBilinear(u, v).r : packed.r;
                var roughness = roughMap ? roughMap.GetPixelBilinear(u, v).r : packed.g;
                return new Color(metallic, occlusion, 0f, 1f - roughness);
            });
        }

        // đưa map opacity vào kênh alpha của map màu
        public static bool WriteColorAlpha(string output, string color, string opacity)
        {
            var colorMap = Load(color);
            var opacityMap = Load(opacity);
            return Write(output, new[] { colorMap, opacityMap }, (u, v) =>
            {
                var c = colorMap ? colorMap.GetPixelBilinear(u, v) : Color.white;
                c.a = opacityMap ? opacityMap.GetPixelBilinear(u, v).r : 1f;
                return c;
            });
        }

        // ảnh PNG có pixel trong suốt hay không
        public static bool HasAlpha(string file)
        {
            if (Path.GetExtension(file).ToLowerInvariant() != ".png") return false;
            var map = Load(file);
            if (!map) return false;
            bool found = false;
            foreach (var pixel in map.GetPixels32())
            {
                if (pixel.a >= 250) continue;
                found = true;
                break;
            }
            Object.DestroyImmediate(map);
            return found;
        }

        // tính từng pixel ở kích thước map lớn nhất rồi ghi PNG
        private static bool Write(string output, Texture2D[] maps, Func<float, float, Color> pixel)
        {
            int width = 0;
            int height = 0;
            foreach (var map in maps)
            {
                if (!map) continue;
                width = Mathf.Max(width, map.width);
                height = Mathf.Max(height, map.height);
            }
            if (width == 0) return false;

            var result = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            try
            {
                var pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = pixel((x + 0.5f) / width, (y + 0.5f) / height);
                result.SetPixels32(pixels);
                File.WriteAllBytes(output, result.EncodeToPNG());
                return true;
            }
            finally
            {
                Object.DestroyImmediate(result);
                foreach (var map in maps)
                    if (map) Object.DestroyImmediate(map);
            }
        }

        // đọc JPG/PNG thành texture đọc được, null nếu không có file
        private static Texture2D Load(string file)
        {
            if (file == null) return null;
            var map = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (map.LoadImage(File.ReadAllBytes(file))) return map;

            Object.DestroyImmediate(map);
            Debug.LogWarning("[VTC Asset Browser] Không đọc được " + Path.GetFileName(file) + ", bỏ qua map này.");
            return null;
        }
    }
}
