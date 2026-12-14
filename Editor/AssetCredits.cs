using System.IO;
using System.Linq;
using UnityEditor;

namespace Vtcong.AssetBrowser.Editor
{
    // ghi nguồn và license của từng asset vào Credits.txt
    internal static class AssetCredits
    {
        private const string FilePath = AssetInstaller.Root + "/Credits.txt";

        // thêm một dòng, bỏ qua nếu asset đã có
        public static void Add(string name, string source, string author, string page)
        {
            var line = $"{name} | {source} | {author} | CC0 1.0 | {page}";
            if (File.Exists(FilePath) && File.ReadLines(FilePath).Contains(line)) return;
            Directory.CreateDirectory(AssetInstaller.Root);
            File.AppendAllText(FilePath, line + "\n");
            AssetDatabase.ImportAsset(FilePath);
        }
    }
}
