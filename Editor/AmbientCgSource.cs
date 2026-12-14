using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Vtcong.AssetBrowser.Editor
{
    // đọc danh sách từ API ambientcg.com
    internal static class AmbientCgSource
    {
        // tìm theo từ khoá, phân trang phía server
        public static async Task<SearchResult> Search(AssetKind kind, string query, int page, int pageSize, CancellationToken token)
        {
            if (kind == AssetKind.Model) return new SearchResult();
            var url = "https://ambientcg.com/api/v2/full_json?sort=popular&include=downloadData,imageData,displayData"
                + $"&type={(kind == AssetKind.Hdri ? "HDRI" : "Material")}&limit={pageSize}&offset={page * pageSize}&q={Uri.EscapeDataString(query)}";
            var json = await AssetHttp.GetJson(url, 24, token);
            return new SearchResult
            {
                Total = (int)(double)json["numberOfResults"],
                Items = ((List<object>)json["foundAssets"]).Select(a => ToItem(kind, (Dictionary<string, object>)a)).Where(i => i.Zips.Count > 0).ToList(),
            };
        }

        // dựng AssetItem từ JSON
        private static AssetItem ToItem(AssetKind kind, Dictionary<string, object> data)
        {
            var id = (string)data["assetId"];
            var item = new AssetItem
            {
                Source = AssetSource.AmbientCg,
                Kind = kind,
                Id = id,
                Name = data.TryGetValue("displayName", out var name) ? name as string : id,
                Author = "ambientCG",
                Thumb = Get(data, "previewImage", "256-JPG-242424") as string,
                Page = "https://ambientcg.com/a/" + id,
            };
            if (!(Get(data, "downloadFolders", "default", "downloadFiletypeCategories", "zip", "downloads") is List<object> downloads)) return item;
            foreach (var download in downloads.Cast<Dictionary<string, object>>())
            {
                var attribute = (string)download["attribute"];
                if (attribute.EndsWith("-PNG")) continue;
                item.Zips[attribute.Replace("-JPG", "")] = ((string)download["downloadLink"], (double)download["size"]);
            }
            return item;
        }

        // file zip ở độ phân giải đã chọn, không có thì lấy bản đầu tiên
        public static (string url, double size) GetZip(AssetItem item, string resolution) =>
            item.Zips.TryGetValue(resolution, out var zip) ? zip : item.Zips.Values.First();

        // đi theo chuỗi key trong JSON lồng nhau
        private static object Get(object node, params string[] keys)
        {
            foreach (var key in keys)
                if (!(node is Dictionary<string, object> dict) || !dict.TryGetValue(key, out node)) return null;
            return node;
        }
    }
}
