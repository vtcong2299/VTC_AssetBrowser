using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Vtcong.AssetBrowser.Editor
{
    // đọc danh sách và file từ api.polyhaven.com
    internal static class PolyHavenSource
    {
        private const string Api = "https://api.polyhaven.com/";
        private static readonly string[] Resolutions = { "1k", "2k", "4k", "8k" };
        private static readonly Dictionary<AssetKind, List<AssetItem>> Lists = new Dictionary<AssetKind, List<AssetItem>>();

        // tìm theo từ khoá, asset tải nhiều đứng trước
        public static async Task<SearchResult> Search(AssetKind kind, string query, int page, int pageSize, CancellationToken token)
        {
            if (!Lists.TryGetValue(kind, out var list)) Lists[kind] = list = await LoadList(kind, token);
            var words = query.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var found = list.Where(i => words.All(i.SearchText.Contains)).ToList();
            return new SearchResult { Total = found.Count, Items = found.Skip(page * pageSize).Take(pageSize).ToList() };
        }

        // tải toàn bộ danh sách của một loại asset
        private static async Task<List<AssetItem>> LoadList(AssetKind kind, CancellationToken token)
        {
            var type = kind == AssetKind.Texture ? "textures" : kind == AssetKind.Hdri ? "hdris" : "models";
            var json = await AssetHttp.GetJson(Api + "assets?t=" + type, 24, token);
            return json
                .Select(p => (id: p.Key, data: (Dictionary<string, object>)p.Value))
                .OrderByDescending(p => p.data.TryGetValue("download_count", out var n) && n is double d ? d : 0)
                .Select(p => ToItem(kind, p.id, p.data))
                .ToList();
        }

        // dựng AssetItem từ JSON
        private static AssetItem ToItem(AssetKind kind, string id, Dictionary<string, object> data)
        {
            var name = data["name"] as string ?? id;
            var tags = new[] { "tags", "categories" }.SelectMany(k => data.TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>());
            return new AssetItem
            {
                Source = AssetSource.PolyHaven,
                Kind = kind,
                Id = id,
                Name = name,
                Author = data.TryGetValue("authors", out var a) && a is Dictionary<string, object> authors ? string.Join(", ", authors.Keys) : "Poly Haven",
                Thumb = (data["thumbnail_url"] as string)?.Replace("format=webp", "format=png"),
                Page = "https://polyhaven.com/a/" + id,
                SearchText = (id + " " + name + " " + string.Join(" ", tags)).ToLowerInvariant(),
            };
        }

        // tổng dung lượng các file cần tải
        public static async Task<double> GetSize(AssetItem item, string resolution, CancellationToken token)
        {
            var sizes = new Dictionary<string, double>();
            CollectSizes(await AssetHttp.GetJson(Api + "files/" + Uri.EscapeDataString(item.Id), 24, token), sizes);
            return (await GetFiles(item, resolution, token)).Sum(url => sizes[url]);
        }

        // gom dung lượng theo URL từ JSON lồng nhau
        private static void CollectSizes(Dictionary<string, object> node, Dictionary<string, double> sizes)
        {
            if (node.TryGetValue("url", out var url) && node.TryGetValue("size", out var size)) sizes[(string)url] = (double)size;
            foreach (var child in node.Values.OfType<Dictionary<string, object>>()) CollectSizes(child, sizes);
        }

        // lấy danh sách URL cần tải cho asset ở độ phân giải đã chọn
        public static async Task<List<string>> GetFiles(AssetItem item, string resolution, CancellationToken token)
        {
            var json = await AssetHttp.GetJson(Api + "files/" + Uri.EscapeDataString(item.Id), 24, token);
            switch (item.Kind)
            {
                case AssetKind.Hdri: return new List<string> { Url(Formats(json["hdri"], resolution), "hdr", "exr") };
                case AssetKind.Model: return ModelFiles(json, resolution);
                default: return TextureFiles(json, resolution);
            }
        }

        // các map cần cho URP, bỏ map trùng khi đã có ARM
        private static List<string> TextureFiles(Dictionary<string, object> json, string resolution)
        {
            var urls = json
                .Where(p => p.Key != "blend" && p.Key != "gltf" && p.Key != "mtlx")
                .Select(p => Url(Formats(p.Value, resolution), "jpg", "png"))
                .Where(u => u != null && TextureMap.Parse(u).Type != MapType.Ignore)
                .ToList();
            if (urls.Any(u => TextureMap.Parse(u).Type == MapType.Arm)) urls.RemoveAll(u => TextureMap.Parse(u).IsMaskPart);
            return urls;
        }

        // FBX và texture đi kèm, đổi EXR sang JPG/PNG khi có
        private static List<string> ModelFiles(Dictionary<string, object> json, string resolution)
        {
            var fbx = (Dictionary<string, object>)Formats(json["fbx"], resolution)["fbx"];
            var urls = new List<string> { (string)fbx["url"] };
            if (!fbx.TryGetValue("include", out var include)) return urls;

            var images = new Dictionary<string, string>();
            foreach (var map in json.Values.OfType<Dictionary<string, object>>())
            foreach (var formats in map.Values.OfType<Dictionary<string, object>>())
            {
                var url = Url(formats, "jpg", "png");
                if (url != null) images[Path.GetFileNameWithoutExtension(url)] = url;
            }
            foreach (var file in ((Dictionary<string, object>)include).Values.Cast<Dictionary<string, object>>())
            {
                var url = (string)file["url"];
                if (url.EndsWith(".exr") && images.TryGetValue(Path.GetFileNameWithoutExtension(url), out var image)) url = image;
                if (TextureMap.Parse(url).Type != MapType.Ignore) urls.Add(url);
            }
            return urls;
        }

        // chọn độ phân giải yêu cầu, không có thì lấy mức gần nhất
        private static Dictionary<string, object> Formats(object map, string resolution)
        {
            if (!(map is Dictionary<string, object> byResolution)) return null;
            int wanted = Array.IndexOf(Resolutions, resolution.ToLowerInvariant());
            var key = Resolutions.OrderBy(r => Math.Abs(Array.IndexOf(Resolutions, r) - wanted)).FirstOrDefault(byResolution.ContainsKey);
            return key == null ? null : byResolution[key] as Dictionary<string, object>;
        }

        // URL của định dạng đầu tiên có trong danh sách
        private static string Url(Dictionary<string, object> formats, params string[] names)
        {
            if (formats == null) return null;
            foreach (var name in names)
                if (formats.TryGetValue(name, out var f) && f is Dictionary<string, object> file) return file["url"] as string;
            return null;
        }
    }
}
