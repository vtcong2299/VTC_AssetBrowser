using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vtcong.AssetBrowser.Editor
{
    // cửa sổ tìm, xem trước và tải asset CC0
    internal class AssetBrowserWindow : EditorWindow
    {
        private const int PageSize = 40;
        private const int LargeMegabytes = 100;
        private const float Cell = 132f;
        private const float DetailWidth = 270f;

        private static readonly string[] SourceNames = { "Poly Haven", "ambientCG", "Kenney" };
        private static readonly string[] KindNames = { "Texture", "HDRI", "Model" };
        private static readonly string[] Resolutions = { "1K", "2K", "4K" };

        [SerializeField] private AssetSource _source;
        [SerializeField] private AssetKind _kind;
        [SerializeField] private string _query = "";
        [SerializeField] private int _resolution;
        [SerializeField] private int _page;
        [SerializeField] private bool _sprites = true;
        [SerializeField] private bool _pixelArt;

        private readonly Dictionary<string, Texture2D> _thumbs = new Dictionary<string, Texture2D>();
        private readonly HashSet<string> _loading = new HashSet<string>();
        private readonly SemaphoreSlim _thumbSlots = new SemaphoreSlim(8);
        private SearchResult _result = new SearchResult();
        private CancellationTokenSource _searchCancel;
        private CancellationTokenSource _downloadCancel;
        private AssetItem _selected;
        private Object _installed;
        private Vector2 _scroll;
        private string _status = "";
        private string _error;
        private float _progress;

        private bool IsDownloading => _downloadCancel != null;

        // mở cửa sổ
        [MenuItem("VTC/Asset Browser", priority = 48)]
        private static void Open()
        {
            var window = GetWindow<AssetBrowserWindow>("Asset Browser");
            window.minSize = new Vector2(720f, 420f);
        }

        // tìm lại khi mở cửa sổ hoặc sau khi reload domain
        private void OnEnable() => Search();

        // huỷ việc đang chạy và giải phóng ảnh xem trước
        private void OnDisable()
        {
            _searchCancel?.Cancel();
            _downloadCancel?.Cancel();
            ClearThumbs();
        }

        // vẽ cửa sổ
        private void OnGUI()
        {
            DrawToolbar();
            if (_source == AssetSource.Kenney) DrawKenney();
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawGrid();
                    DrawDetail();
                }
                DrawPaging();
            }
            DrawStatus();
        }

        // thanh chọn nguồn, loại và ô tìm kiếm
        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUI.BeginChangeCheck();
                _source = (AssetSource)GUILayout.Toolbar((int)_source, SourceNames, EditorStyles.toolbarButton, GUILayout.Width(250f));
                if (_source != AssetSource.Kenney)
                {
                    GUILayout.Space(8f);
                    _kind = (AssetKind)EditorGUILayout.Popup((int)_kind, KindNames, EditorStyles.toolbarPopup, GUILayout.Width(80f));
                    _query = EditorGUILayout.DelayedTextField(_query, EditorStyles.toolbarSearchField);
                }
                else GUILayout.FlexibleSpace();
                if (!EditorGUI.EndChangeCheck()) return;
                _page = 0;
                Search();
            }
        }

        // lưới ảnh kết quả
        private void DrawGrid()
        {
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                if (_result.Items.Count == 0) EditorGUILayout.HelpBox(EmptyMessage(), _error == null ? MessageType.Info : MessageType.Error);

                int columns = Mathf.Max(1, (int)((position.width - DetailWidth - 24f) / Cell));
                for (int i = 0; i < _result.Items.Count; i += columns)
                {
                    using (new EditorGUILayout.HorizontalScope())
                        for (int c = i; c < Mathf.Min(i + columns, _result.Items.Count); c++) DrawCell(_result.Items[c]);
                }
            }
        }

        // câu báo khi lưới trống
        private string EmptyMessage()
        {
            if (_error != null) return _error;
            if (_searchCancel != null) return "Đang tìm...";
            if (_source == AssetSource.AmbientCg && _kind == AssetKind.Model) return "Model chỉ hỗ trợ nguồn Poly Haven.";
            return "Không có kết quả. Thử từ khoá tiếng Anh khác, ví dụ: brick, wood, sunset.";
        }

        // một ô ảnh kèm tên
        private void DrawCell(AssetItem item)
        {
            var rect = GUILayoutUtility.GetRect(Cell, Cell + 18f, GUILayout.Width(Cell), GUILayout.Height(Cell + 18f));
            var image = new Rect(rect.x + 3f, rect.y + 3f, Cell - 6f, Cell - 6f);
            if (item == _selected) EditorGUI.DrawRect(rect, new Color(0.24f, 0.49f, 0.9f, 0.6f));
            EditorGUI.DrawRect(image, new Color(0f, 0f, 0f, 0.25f));
            var thumb = Thumb(item);
            if (thumb) GUI.DrawTexture(image, thumb, ScaleMode.ScaleToFit);
            GUI.Label(new Rect(rect.x + 3f, rect.yMax - 19f, Cell - 6f, 18f), new GUIContent(item.Name, item.Name), EditorStyles.miniLabel);
            if (!GUI.Button(rect, GUIContent.none, GUIStyle.none)) return;

            _selected = item;
            _installed = AssetInstaller.Find(item);
        }

        // cột thông tin và nút thao tác của asset đang chọn
        private void DrawDetail()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(DetailWidth), GUILayout.ExpandHeight(true)))
            {
                if (_selected == null)
                {
                    EditorGUILayout.LabelField("Chọn một asset để tải.", EditorStyles.wordWrappedLabel);
                    return;
                }
                var thumb = Thumb(_selected);
                var image = GUILayoutUtility.GetRect(DetailWidth - 12f, 200f);
                if (thumb) GUI.DrawTexture(image, thumb, ScaleMode.ScaleToFit);
                EditorGUILayout.LabelField(_selected.Name, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Tác giả: " + _selected.Author, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("License: CC0, dùng thương mại được, không cần ghi nguồn", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Mở trang web", EditorStyles.linkLabel)) Application.OpenURL(_selected.Page);

                EditorGUILayout.Space();
                _resolution = EditorGUILayout.Popup("Độ phân giải", _resolution, Resolutions);
                using (new EditorGUI.DisabledScope(IsDownloading))
                    if (GUILayout.Button(_installed ? "Tải lại" : "Tải về", GUILayout.Height(28f))) Download(_selected, Resolutions[_resolution]);
                if (_installed) DrawInstalled();
                GUILayout.FlexibleSpace();
                if (_selected.Source == AssetSource.PolyHaven && GUILayout.Button("Powered by Poly Haven", EditorStyles.linkLabel)) Application.OpenURL("https://polyhaven.com");
            }
        }

        // nút dùng asset đã tải
        private void DrawInstalled()
        {
            if (GUILayout.Button("Chọn trong Project")) Ping(_installed);
            if (_selected.Kind == AssetKind.Hdri && GUILayout.Button("Đặt làm Skybox")) SetSkybox((Material)_installed);
            if (_selected.Kind != AssetKind.Texture) return;
            using (new EditorGUI.DisabledScope(Selection.gameObjects.Length == 0))
                if (GUILayout.Button("Gán cho object đang chọn")) Assign((Material)_installed);
        }

        // chuyển trang kết quả
        private void DrawPaging()
        {
            int pages = Mathf.Max(1, Mathf.CeilToInt(_result.Total / (float)PageSize));
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_page == 0))
                    if (GUILayout.Button("‹ Trước", GUILayout.Width(80f))) ChangePage(-1);
                GUILayout.Label($"Trang {_page + 1}/{pages} ({_result.Total} asset)");
                using (new EditorGUI.DisabledScope(_page + 1 >= pages))
                    if (GUILayout.Button("Sau ›", GUILayout.Width(80f))) ChangePage(1);
                GUILayout.FlexibleSpace();
            }
        }

        // nhập file zip của Kenney
        private void DrawKenney()
        {
            EditorGUILayout.HelpBox("Kenney không có API tải tự động.\n1. Mở kenney.nl, chọn bộ asset và tải file ZIP.\n2. Bấm Nhập file ZIP, tool tự giải nén vào Assets/_AssetBrowser/Kenney.\nAsset của Kenney dùng license CC0.", MessageType.Info);
            if (GUILayout.Button("1. Mở kenney.nl", GUILayout.Height(28f))) Application.OpenURL(KenneyImporter.Site);
            _sprites = EditorGUILayout.Toggle("Ảnh là Sprite (2D/UI)", _sprites);
            using (new EditorGUI.DisabledScope(!_sprites)) _pixelArt = EditorGUILayout.Toggle("Pixel art", _pixelArt);
            if (GUILayout.Button("2. Nhập file ZIP...", GUILayout.Height(28f))) ImportKenney();
            GUILayout.FlexibleSpace();
        }

        // dòng trạng thái và thanh tiến độ
        private void DrawStatus()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (!IsDownloading)
                {
                    GUILayout.Label(_status);
                    return;
                }
                EditorGUI.ProgressBar(GUILayoutUtility.GetRect(100f, 16f, GUILayout.ExpandWidth(true)), _progress, _status);
                if (GUILayout.Button("Huỷ", EditorStyles.toolbarButton, GUILayout.Width(50f))) _downloadCancel.Cancel();
            }
        }

        // sang trang khác
        private void ChangePage(int step)
        {
            _page += step;
            _scroll = Vector2.zero;
            Search();
        }

        // tìm theo lựa chọn hiện tại, huỷ lần tìm trước
        private async void Search()
        {
            _searchCancel?.Cancel();
            _searchCancel = null;
            _error = null;
            _selected = null;
            _result = new SearchResult();
            if (_source == AssetSource.Kenney) return;

            var cancel = _searchCancel = new CancellationTokenSource();
            try
            {
                var result = _source == AssetSource.PolyHaven
                    ? await PolyHavenSource.Search(_kind, _query, _page, PageSize, cancel.Token)
                    : await AmbientCgSource.Search(_kind, _query, _page, PageSize, cancel.Token);
                if (cancel.IsCancellationRequested) return;
                ClearThumbs();
                _result = result;
            }
            catch (Exception e)
            {
                if (cancel.IsCancellationRequested) return;
                _error = "Không tải được danh sách, kiểm tra mạng rồi tìm lại. " + e.Message;
            }
            if (_searchCancel == cancel) _searchCancel = null;
            Repaint();
        }

        // tải asset và import vào project
        private async void Download(AssetItem item, string resolution)
        {
            _downloadCancel = new CancellationTokenSource();
            try
            {
                var megabytes = await AssetInstaller.GetSize(item, resolution, _downloadCancel.Token) / 1048576;
                if (megabytes > LargeMegabytes && !EditorUtility.DisplayDialog("File lớn", $"{item.Name} ({resolution}) nặng {megabytes:0} MB. Vẫn tải?", "Tải", "Huỷ")) throw new OperationCanceledException();
                var asset = await AssetInstaller.Install(item, resolution, SetProgress, _downloadCancel.Token);
                _status = $"Đã tải {item.Name} ({resolution}) vào {AssetInstaller.Folder(item)}";
                if (_selected == item) _installed = asset;
                Ping(asset);
            }
            catch (OperationCanceledException)
            {
                _status = "Đã huỷ tải " + item.Name;
            }
            catch (Exception e)
            {
                _status = $"Lỗi khi tải {item.Name}: {e.Message}";
                Debug.LogException(e);
            }
            finally
            {
                _downloadCancel = null;
                if (this) Repaint();
            }
        }

        // cập nhật thanh tiến độ
        private void SetProgress(string status, float progress)
        {
            _status = status;
            _progress = progress;
            if (this) Repaint();
        }

        // chọn file zip rồi nhập
        private void ImportKenney()
        {
            var zip = EditorUtility.OpenFilePanel("Chọn file ZIP của Kenney", "", "zip");
            if (string.IsNullOrEmpty(zip)) return;
            try
            {
                var folder = KenneyImporter.Import(zip, _sprites, _sprites && _pixelArt);
                _status = "Đã nhập " + AssetDatabase.GetAssetPath(folder);
                Ping(folder);
            }
            catch (Exception e)
            {
                _status = "Lỗi khi nhập ZIP: " + e.Message;
                Debug.LogException(e);
            }
            GUIUtility.ExitGUI();
        }

        // lấy ảnh xem trước, chưa có thì tải nền
        private Texture2D Thumb(AssetItem item)
        {
            if (string.IsNullOrEmpty(item.Thumb)) return null;
            if (_thumbs.TryGetValue(item.Thumb, out var thumb)) return thumb;
            if (_loading.Add(item.Thumb)) _ = LoadThumb(item.Thumb);
            return null;
        }

        // tải một ảnh xem trước, tối đa 8 ảnh cùng lúc
        private async Task LoadThumb(string url)
        {
            await _thumbSlots.WaitAsync();
            try
            {
                if (!this || !_loading.Contains(url)) return;
                var bytes = await AssetHttp.GetBytes(url, 24 * 30, CancellationToken.None);
                if (!this || !_loading.Contains(url)) return;
                var texture = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                texture.LoadImage(bytes);
                _thumbs[url] = texture;
                Repaint();
            }
            catch (Exception)
            {
                _thumbs[url] = null;
            }
            finally
            {
                _thumbSlots.Release();
            }
        }

        // xoá ảnh xem trước của trang cũ
        private void ClearThumbs()
        {
            foreach (var thumb in _thumbs.Values)
                if (thumb) DestroyImmediate(thumb);
            _thumbs.Clear();
            _loading.Clear();
        }

        // chọn và làm nổi asset trong Project
        private static void Ping(Object asset)
        {
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        // đặt skybox cho scene đang mở
        private static void SetSkybox(Material material)
        {
            RenderSettings.skybox = material;
            DynamicGI.UpdateEnvironment();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        // gán Material cho Renderer của các object đang chọn, có Undo
        private static void Assign(Material material)
        {
            foreach (var target in Selection.gameObjects)
            {
                if (!target.TryGetComponent(out Renderer renderer)) continue;
                Undo.RecordObject(renderer, "Gán Material");
                renderer.sharedMaterial = material;
            }
        }
    }
}
