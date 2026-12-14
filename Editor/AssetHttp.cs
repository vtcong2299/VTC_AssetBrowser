using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Vtcong.AssetBrowser.Editor
{
    // tải JSON, ảnh, file và cache trong Library/VtcAssetBrowser
    internal static class AssetHttp
    {
        private const string CacheFolder = "Library/VtcAssetBrowser";

        private static readonly HttpClient Http = CreateClient();

        // tạo HttpClient có tên riêng theo điều khoản API Poly Haven
        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("VTC_AssetBrowser/0.1");
            return client;
        }

        // đọc JSON, dùng bản cache nếu chưa quá số giờ cho trước
        public static async Task<Dictionary<string, object>> GetJson(string url, double cacheHours, CancellationToken token)
        {
            var bytes = await GetBytes(url, cacheHours, token);
            return (Dictionary<string, object>)MiniJson.Parse(Encoding.UTF8.GetString(bytes));
        }

        // đọc dữ liệu nhỏ, có cache trên đĩa
        public static async Task<byte[]> GetBytes(string url, double cacheHours, CancellationToken token)
        {
            var cache = Path.Combine(CacheFolder, Hash128.Compute(url).ToString());
            if (File.Exists(cache) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cache)).TotalHours < cacheHours) return File.ReadAllBytes(cache);

            using var response = await Http.GetAsync(url, token);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllBytes(cache, bytes);
            return bytes;
        }

        // tải file lớn ở luồng nền, báo tiến độ 0..1 trên main thread
        public static async Task Download(string url, string path, Action<float> onProgress, CancellationToken token)
        {
            if (!url.StartsWith("https://")) throw new InvalidOperationException("Chỉ tải qua https: " + url);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var progress = new float[1];
            var download = Task.Run(() => Write(url, path, progress, token), token);
            while (!download.IsCompleted)
            {
                onProgress?.Invoke(progress[0]);
                await Task.WhenAny(download, Task.Delay(100));
            }
            await download;
        }

        // ghi nội dung URL ra file, chạy ngoài main thread
        private static async Task Write(string url, string path, float[] progress, CancellationToken token)
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            using var input = await response.Content.ReadAsStreamAsync();
            using var output = File.Create(path);
            var buffer = new byte[1 << 17];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
            {
                output.Write(buffer, 0, read);
                done += read;
                if (total > 0) progress[0] = (float)done / total;
            }
            if (total > 0 && done != total) throw new IOException("File tải về thiếu dữ liệu: " + url);
        }
    }
}
