using System.Collections.Generic;

namespace Vtcong.AssetBrowser.Editor
{
    internal enum AssetSource { PolyHaven, AmbientCg, Kenney }

    internal enum AssetKind { Texture, Hdri, Model }

    // một asset trong kết quả tìm kiếm
    internal class AssetItem
    {
        public AssetSource Source;
        public AssetKind Kind;
        public string Id;
        public string Name;
        public string Author;
        public string Thumb;
        public string Page;
        public string SearchText;

        // ambientCG: độ phân giải (1K, 2K, 4K) -> file zip
        public readonly Dictionary<string, (string url, double size)> Zips = new Dictionary<string, (string url, double size)>();
    }

    internal class SearchResult
    {
        public List<AssetItem> Items = new List<AssetItem>();
        public int Total;
    }
}
