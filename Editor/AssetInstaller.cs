using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vtcong.AssetBrowser.Editor
{
    // tải asset vào Assets/_AssetBrowser, chỉnh import và tạo Material URP
    internal static class AssetInstaller
    {
        public const string Root = "Assets/_AssetBrowser";
        private const string Staging = "Temp/VtcAssetBrowser";

        private enum Surface { Opaque, Cutout, Glass }

        // thư mục đích của một asset
        public static string Folder(AssetItem item) => $"{Root}/{item.Source}/{Safe(item.Id)}";

        // asset chính đã tải (Material hoặc FBX), null nếu chưa tải
        public static Object Find(AssetItem item)
        {
            var folder = Folder(item);
            if (!AssetDatabase.IsValidFolder(folder)) return null;
            var guids = AssetDatabase.FindAssets(item.Kind == AssetKind.Model ? "t:Model" : "t:Material", new[] { folder });
            return guids.Length == 0 ? null : AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guids[0]));
        }

        // tổng dung lượng cần tải, tính bằng byte
        public static async Task<double> GetSize(AssetItem item, string resolution, CancellationToken token) =>
            item.Source == AssetSource.AmbientCg ? AmbientCgSource.GetZip(item, resolution).size : await PolyHavenSource.GetSize(item, resolution, token);

        // tải và import một asset, trả về asset chính
        public static async Task<Object> Install(AssetItem item, string resolution, Action<string, float> onProgress, CancellationToken token)
        {
            var staging = $"{Staging}/{Safe(item.Id)}";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            try
            {
                if (item.Source == AssetSource.AmbientCg) await DownloadZip(item, resolution, staging, onProgress, token);
                else await DownloadFiles(item, resolution, staging, onProgress, token);

                token.ThrowIfCancellationRequested();
                onProgress?.Invoke("Đang import vào Unity...", 1f);
                var main = Import(item, staging, SizeOf(resolution));
                AssetCredits.Add(item.Name, item.Source.ToString(), item.Author, item.Page);
                return main;
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        // tải từng file lẻ của Poly Haven
        private static async Task DownloadFiles(AssetItem item, string resolution, string staging, Action<string, float> onProgress, CancellationToken token)
        {
            var urls = await PolyHavenSource.GetFiles(item, resolution, token);
            for (int i = 0; i < urls.Count; i++)
            {
                var name = Safe(Path.GetFileName(new Uri(urls[i]).LocalPath));
                int index = i;
                await AssetHttp.Download(urls[i], $"{staging}/{name}", p => onProgress?.Invoke($"Đang tải {name}", (index + p) / urls.Count), token);
            }
        }

        // tải zip của ambientCG, chỉ lấy ảnh cần dùng
        private static async Task DownloadZip(AssetItem item, string resolution, string staging, Action<string, float> onProgress, CancellationToken token)
        {
            var zip = staging + ".zip";
            try
            {
                await AssetHttp.Download(AmbientCgSource.GetZip(item, resolution).url, zip, p => onProgress?.Invoke($"Đang tải {item.Id}", p), token);
                using var archive = ZipFile.OpenRead(zip);
                foreach (var entry in archive.Entries)
                {
                    var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                    bool needed = item.Kind == AssetKind.Hdri
                        ? extension == ".exr" || extension == ".hdr"
                        : (extension == ".jpg" || extension == ".png") && TextureMap.Parse(entry.Name).Type != MapType.Ignore;
                    if (needed) entry.ExtractToFile($"{staging}/{Safe(entry.Name)}", true);
                }
            }
            finally
            {
                if (File.Exists(zip)) File.Delete(zip);
            }
        }

        // chuyển file đã tải vào Assets và dựng Material
        private static Object Import(AssetItem item, string staging, int maxSize)
        {
            var folder = Folder(item);
            Directory.CreateDirectory(folder);
            if (item.Kind == AssetKind.Hdri) return ImportHdri(item, staging, folder, maxSize);

            var materials = ImportMaterials(staging, folder, maxSize);
            if (item.Kind == AssetKind.Model) return ImportModel(staging, folder, materials);
            if (materials.Count == 0) throw new InvalidOperationException($"Không tìm thấy map màu trong {item.Name}");
            return materials.Values.First();
        }

        // mỗi nhóm texture thành một Material
        private static Dictionary<string, Material> ImportMaterials(string staging, string folder, int maxSize)
        {
            var materials = new Dictionary<string, Material>();
            var groups = Directory.GetFiles(staging).Select(TextureMap.Parse).Where(m => m.Type != MapType.Ignore).GroupBy(m => m.Group);
            foreach (var group in groups)
            {
                string Map(MapType type) => group.Where(m => m.Type == type).OrderBy(m => m.File).FirstOrDefault()?.File;

                var color = Map(MapType.Color);
                if (color == null) continue;
                var opacity = Map(MapType.Opacity);
                bool hasAlpha = opacity != null || TextureComposer.HasAlpha(color);
                var surface = !hasAlpha ? Surface.Opaque : Regex.IsMatch(group.Key, "glass|lens", RegexOptions.IgnoreCase) ? Surface.Glass : Surface.Cutout;
                if (opacity != null)
                {
                    var merged = $"{staging}/{group.Key}_ColorAlpha.png";
                    if (TextureComposer.WriteColorAlpha(merged, color, opacity)) color = merged;
                }
                var mask = $"{staging}/{group.Key}_Mask.png";
                if (!TextureComposer.WriteMask(mask, Map(MapType.Arm), Map(MapType.Rough), Map(MapType.Metal), Map(MapType.Ao))) mask = null;

                materials[group.Key] = BuildMaterial($"{folder}/{group.Key}.mat",
                    ImportTexture(color, folder, maxSize, MapType.Color, hasAlpha),
                    ImportTexture(Map(MapType.Normal), folder, maxSize, MapType.Normal),
                    ImportTexture(mask, folder, maxSize, MapType.Arm),
                    ImportTexture(Map(MapType.Emission), folder, maxSize, MapType.Emission),
                    surface);
            }
            return materials;
        }

        // chép một texture vào project và đặt import setting theo loại map
        private static Texture2D ImportTexture(string source, string folder, int maxSize, MapType type, bool hasAlpha = false)
        {
            if (source == null) return null;
            var path = CopyTo(source, folder);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = type == MapType.Normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = type == MapType.Color || type == MapType.Emission;
            importer.alphaIsTransparency = hasAlpha;
            importer.maxTextureSize = maxSize;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // tạo hoặc cập nhật Material URP/Lit, giữ nguyên GUID khi tải lại
        private static Material BuildMaterial(string path, Texture2D color, Texture2D normal, Texture2D mask, Texture2D emission, Surface surface)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("Project không có URP. Asset Browser chỉ tạo Material cho URP.");

            var material = LoadOrCreate(path, shader);
            material.SetTexture("_BaseMap", color);
            material.SetTexture("_BumpMap", normal);
            material.SetTexture("_MetallicGlossMap", mask);
            material.SetTexture("_OcclusionMap", mask);
            material.SetTexture("_EmissionMap", emission);
            material.SetColor("_BaseColor", Color.white);
            material.SetColor("_EmissionColor", emission ? Color.white : Color.black);
            material.SetFloat("_Smoothness", mask ? 1f : 0.5f);
            SetSurface(material, surface);
            material.globalIlluminationFlags = emission ? MaterialGlobalIlluminationFlags.BakedEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            SetKeyword(material, "_NORMALMAP", normal);
            SetKeyword(material, "_METALLICSPECGLOSSMAP", mask);
            SetKeyword(material, "_OCCLUSIONMAP", mask);
            SetKeyword(material, "_EMISSION", emission);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        // đục, cắt alpha (lá cây) hoặc trong suốt (kính)
        private static void SetSurface(Material material, Surface surface)
        {
            bool cutout = surface == Surface.Cutout;
            bool glass = surface == Surface.Glass;
            material.SetFloat("_Surface", glass ? 1f : 0f);
            material.SetFloat("_AlphaClip", cutout ? 1f : 0f);
            material.SetFloat("_Cull", cutout ? 0f : 2f);
            material.SetFloat("_SrcBlend", glass ? (float)BlendMode.SrcAlpha : (float)BlendMode.One);
            material.SetFloat("_DstBlend", glass ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            material.SetFloat("_SrcBlendAlpha", 1f);
            material.SetFloat("_DstBlendAlpha", glass ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            material.SetFloat("_ZWrite", glass ? 0f : 1f);
            material.SetOverrideTag("RenderType", glass ? "Transparent" : cutout ? "TransparentCutout" : "Opaque");
            material.renderQueue = (int)(glass ? RenderQueue.Transparent : cutout ? RenderQueue.AlphaTest : RenderQueue.Geometry);
            SetKeyword(material, "_SURFACE_TYPE_TRANSPARENT", glass);
            SetKeyword(material, "_ALPHATEST_ON", cutout);
        }

        // import FBX rồi gán Material vào đúng slot theo tên
        private static Object ImportModel(string staging, string folder, Dictionary<string, Material> materials)
        {
            var path = CopyTo(Directory.GetFiles(staging, "*.fbx").First(), folder);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.importCameras = false;
            importer.importLights = false;
            foreach (var slot in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>().ToList())
            {
                var material = MatchMaterial(slot.name, materials);
                if (material) importer.AddRemap(new AssetImporter.SourceAssetIdentifier(slot), material);
                else Debug.LogWarning($"[VTC Asset Browser] Chưa có texture cho slot '{slot.name}' của {Path.GetFileName(path)}, hãy gán Material bằng tay.");
            }
            importer.SaveAndReimport();
            return AssetDatabase.LoadMainAssetAtPath(path);
        }

        // tìm Material có tên khớp nhất với slot trong FBX
        private static Material MatchMaterial(string slot, Dictionary<string, Material> materials)
        {
            if (materials.Count == 1) return materials.Values.First();
            var key = Normalize(slot);
            return materials
                .Select(p => (name: Normalize(p.Key), material: p.Value))
                .Where(p => p.name == key || p.name.EndsWith(key) || key.EndsWith(p.name))
                .OrderByDescending(p => p.name == key)
                .ThenByDescending(p => p.name.Length)
                .Select(p => p.material)
                .FirstOrDefault();
        }

        // import HDRI thành Cubemap và tạo Material Skybox
        private static Object ImportHdri(AssetItem item, string staging, string folder, int maxSize)
        {
            var path = CopyTo(Directory.GetFiles(staging).First(), folder);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureShape = TextureImporterShape.TextureCube;
            importer.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
            importer.maxTextureSize = maxSize;
            importer.SaveAndReimport();

            var material = LoadOrCreate($"{folder}/{Safe(item.Id)}_Skybox.mat", Shader.Find("Skybox/Cubemap"));
            material.SetTexture("_Tex", AssetDatabase.LoadAssetAtPath<Cubemap>(path));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        // đọc Material đã có hoặc tạo mới
        private static Material LoadOrCreate(string path, Shader shader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material)
            {
                material.shader = shader;
                return material;
            }
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // chép file vào thư mục trong Assets và import ngay
        private static string CopyTo(string source, string folder)
        {
            var path = $"{folder}/{Path.GetFileName(source)}";
            File.Copy(source, path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        // bật/tắt keyword của Material
        private static void SetKeyword(Material material, string keyword, bool on)
        {
            if (on) material.EnableKeyword(keyword);
            else material.DisableKeyword(keyword);
        }

        // bỏ ký tự không hợp lệ để không ghi ra ngoài thư mục đích
        public static string Safe(string name) => Regex.Replace(name, @"[^\w\-. ]", "_").Trim('.', ' ');

        // tên viết thường, chỉ giữ chữ và số
        private static string Normalize(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");

        // "2K" -> 2048
        private static int SizeOf(string resolution) => int.Parse(resolution.TrimEnd('K', 'k')) * 1024;
    }
}
