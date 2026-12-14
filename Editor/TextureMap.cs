using System.IO;
using System.Text.RegularExpressions;

namespace Vtcong.AssetBrowser.Editor
{
    internal enum MapType { Ignore, Color, Normal, Arm, Rough, Metal, Ao, Opacity, Emission }

    // loại map và tên nhóm vật liệu, suy ra từ tên file
    internal class TextureMap
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Resolution = new Regex(@"[_-]\d+k(-(jpg|png))?$", Options);

        private static readonly (MapType type, Regex regex)[] Rules =
        {
            (MapType.Color, new Regex(@"_(diff|diffuse|color|coll?|albedo|basecolor)(_?\d+)?$", Options)),
            (MapType.Normal, new Regex(@"_(nor_gl|normalgl)$", Options)),
            (MapType.Arm, new Regex(@"_arm$", Options)),
            (MapType.Rough, new Regex(@"_rough(ness)?$", Options)),
            (MapType.Metal, new Regex(@"_metal(lic|ness)?$", Options)),
            (MapType.Ao, new Regex(@"_(ao|ambientocclusion)$", Options)),
            (MapType.Opacity, new Regex(@"_(alpha|opacity)$", Options)),
            (MapType.Emission, new Regex(@"_(emission|emissive)$", Options)),
        };

        public string File;
        public string Group;
        public MapType Type;

        public bool IsMaskPart => Type == MapType.Rough || Type == MapType.Metal || Type == MapType.Ao;

        // đọc loại map từ đường dẫn hoặc URL
        public static TextureMap Parse(string file)
        {
            var name = Resolution.Replace(Path.GetFileNameWithoutExtension(file), "");
            foreach (var (type, regex) in Rules)
            {
                if (!regex.IsMatch(name)) continue;
                return new TextureMap { File = file, Type = type, Group = Resolution.Replace(regex.Replace(name, ""), "") };
            }
            return new TextureMap { File = file, Type = MapType.Ignore, Group = name };
        }
    }
}
