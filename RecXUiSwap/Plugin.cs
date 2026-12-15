using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RecXUiSwap
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInProcess("RecRoom.exe")]
    [BepInProcess("Recroom_Release.exe")]
    public sealed class Plugin : BasePlugin
    {
        public const string PluginGuid = "org.recx.uiswap";
        public const string PluginName = "RecX UI Image Swap";
        public const string PluginVersion = "0.1.8";

        internal static ManualLogSource PluginLog;
        internal static ConfigEntry<string> LogoTarget;
        internal static ConfigEntry<string> LoadingLogoTarget;
        internal static ConfigEntry<string> ReadyLogoTarget;
        internal static ConfigEntry<string> SwitchAccountLogoTarget;
        internal static ConfigEntry<string> BackgroundTarget;
        internal static ConfigEntry<bool> LogImages;
        internal static ConfigEntry<float> ScanInterval;

        internal static string PluginDirectory => Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

        public override void Load()
        {
            const string titleRoot = "TitleScreenUI/[TitleRRUIRoot]/Surface/Mask/Content/Router/";
            PluginLog = Log;
            LogoTarget = Config.Bind("Swap", "Logo target", titleRoot + "Page: (TitleConnectionError)(Clone)/(TitleConnectionError)(Clone)/Page - Place Windowed Page Here/(TitleLoadingScreenBase) Connection Error/Root/Content/[Icon] Rec Room Logo/Image - Change Icon Here", "Exact Unity object name or hierarchy path for the logo. Leave blank to only inspect the UI.");
            LoadingLogoTarget = Config.Bind("Swap", "Loading logo target", titleRoot + "Page: (TitleLoadingScreen)(Clone)/(TitleLoadingScreen)(Clone)/Page - Place Windowed Page Here/[TitleLoadingScreenBase] Title Loading Screen/Root/Content/[Icon] Rec Room Logo/Image - Change Icon Here", "Exact hierarchy path of the loading page logo. Uses the same logo.png.");
            ReadyLogoTarget = Config.Bind("Swap", "Ready logo target", titleRoot + "Page: (TitleScreenCachedAccount)(Clone)/(TitleScreenCachedAccount)(Clone)/Page - Place Windowed Page Here/[TitleScreenBase] Cached Account/Root/[Icon]/Image - Change Icon Here", "Exact hierarchy path of the Ready to Play page logo. Uses the same logo.png.");
            SwitchAccountLogoTarget = Config.Bind("Swap", "Switch account logo target", titleRoot + "Page: (SwitchAccountLoadingScreen)(Clone)/(SwitchAccountLoadingScreen)(Clone)/Page - Place Windowed Page Here/(TitleLoadingScreenBase) Switch Account Loading Screen/Root/Content/[Icon] Rec Room Logo/Image - Change Icon Here", "Exact hierarchy path of the Switch Account loading page logo. Uses the same logo.png.");
            BackgroundTarget = Config.Bind("Swap", "Background target", "", "Exact Unity object name or hierarchy path for the background. Leave blank to only inspect the UI.");
            LogImages = Config.Bind("Diagnostics", "Log UI images", false, "Write active Unity UI Image and RawImage names to BepInEx/LogOutput.log.");
            ScanInterval = Config.Bind("Diagnostics", "Scan interval seconds", 2f, "How often to inspect the active UI. Minimum is 0.5 seconds.");

            AddComponent<UiSwapBehaviour>();
            Log.LogInfo("Loaded. Put logo.png and background.png beside RecXUiSwap.dll; configure target names after reviewing the UI scan log.");
        }
    }

    public sealed class UiSwapBehaviour : MonoBehaviour
    {
        private readonly HashSet<int> _logged = new HashSet<int>();
        private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private float _nextScan;
        private Canvas.WillRenderCanvases _beforeRender;
        private readonly List<Image> _loadingLogos = new List<Image>();
        private readonly List<Image> _errorLogos = new List<Image>();
        private readonly List<Image> _readyLogos = new List<Image>();
        private readonly List<Image> _switchAccountLogos = new List<Image>();
        private readonly Dictionary<string, string[]> _pathParts = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<IntPtr, ReadyLayout> _readyLayouts = new Dictionary<IntPtr, ReadyLayout>();
        private readonly List<IntPtr> _staleLayouts = new List<IntPtr>();
        private float _nextTitleSearch;
        private float _nextRootSearch;
        private GameObject _titleRoot;
        private bool _searchTitle;

        private struct ReadyLayout
        {
            public RectTransform Rect;
            public Vector3 Scale;
            public Vector2 Position;
            public bool Seen;
        }

        public UiSwapBehaviour(IntPtr ptr) : base(ptr) { }

        private void OnEnable()
        {
            _beforeRender = (Action)ReplaceTitleLogos;
            Canvas.preWillRenderCanvases += _beforeRender;
        }

        private void OnDisable()
        {
            if (_beforeRender != null)
                Canvas.preWillRenderCanvases -= _beforeRender;
            _beforeRender = null;
            RestoreReadyLayout();
        }

        private void ReplaceTitleLogos()
        {
            // Follow the title UI itself rather than the TitleScreen scene: the UI can draw before that
            // scene reports loaded. Outside the title screen this is one root lookup every 0.1 seconds.
            if (_titleRoot == null || !_titleRoot.activeInHierarchy)
            {
                if (Time.unscaledTime < _nextRootSearch)
                    return;
                _nextRootSearch = Time.unscaledTime + 0.1f;
                _titleRoot = GameObject.Find("/TitleScreenUI");
                if (_titleRoot == null || !_titleRoot.activeInHierarchy)
                {
                    if (_readyLayouts.Count > 0)
                        RestoreReadyLayout();
                    return;
                }
                _nextTitleSearch = 0f;
            }

            // Re-search the title UI a few times a second so a second copy of a page is also caught.
            _searchTitle = Time.unscaledTime >= _nextTitleSearch;
            if (_searchTitle)
                _nextTitleSearch = Time.unscaledTime + 0.25f;

            ReplaceTitleLogo(Plugin.LoadingLogoTarget.Value, _loadingLogos);
            ReplaceTitleLogo(Plugin.LogoTarget.Value, _errorLogos);
            ReplaceTitleLogo(Plugin.ReadyLogoTarget.Value, _readyLogos);
            FitReadyLogos();
            ReplaceTitleLogo(Plugin.SwitchAccountLogoTarget.Value, _switchAccountLogos);
        }

        private void FitReadyLogos()
        {
            Sprite sprite;
            _sprites.TryGetValue("logo.png", out sprite);

            List<IntPtr> keys = _staleLayouts;
            keys.Clear();
            foreach (IntPtr key in _readyLayouts.Keys)
                keys.Add(key);
            for (int i = 0; i < keys.Count; i++)
            {
                ReadyLayout layout = _readyLayouts[keys[i]];
                layout.Seen = false;
                _readyLayouts[keys[i]] = layout;
            }

            for (int i = 0; i < _readyLogos.Count; i++)
            {
                Image logo = _readyLogos[i];
                if (sprite == null || logo == null || logo.sprite != sprite)
                    continue;

                RectTransform rect = logo.rectTransform;
                ReadyLayout layout;
                if (!_readyLayouts.TryGetValue(rect.Pointer, out layout))
                    layout = new ReadyLayout { Rect = rect, Scale = rect.localScale, Position = rect.anchoredPosition };
                layout.Seen = true;
                _readyLayouts[rect.Pointer] = layout;
                FitReadyLogo(layout);
            }

            // Put back any slot that no longer shows the Rec-X logo.
            for (int i = 0; i < keys.Count; i++)
            {
                ReadyLayout layout = _readyLayouts[keys[i]];
                if (layout.Seen)
                    continue;
                Restore(layout);
                _readyLayouts.Remove(keys[i]);
            }
        }

        private static void FitReadyLogo(ReadyLayout layout)
        {
            // Scale about the slot's center, then lift the artwork clear of the account card.
            const float scale = 0.90f;
            const float lift = 0.14f;
            RectTransform rect = layout.Rect;
            Vector2 center = rect.rect.center;
            Vector2 position = layout.Position + new Vector2(
                layout.Scale.x * (1f - scale) * center.x,
                layout.Scale.y * ((1f - scale) * center.y + lift * rect.rect.height));
            Vector3 size = new Vector3(layout.Scale.x * scale, layout.Scale.y * scale, layout.Scale.z);
            if (rect.localScale != size)
                rect.localScale = size;
            if (rect.anchoredPosition != position)
                rect.anchoredPosition = position;
        }

        private static void Restore(ReadyLayout layout)
        {
            if (layout.Rect == null)
                return;
            layout.Rect.localScale = layout.Scale;
            layout.Rect.anchoredPosition = layout.Position;
        }

        private void RestoreReadyLayout()
        {
            foreach (ReadyLayout layout in _readyLayouts.Values)
                Restore(layout);
            _readyLayouts.Clear();
        }

        private void ReplaceTitleLogo(string path, List<Image> logos)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("TitleScreenUI/", StringComparison.Ordinal))
                return;

            bool stale = _searchTitle || logos.Count == 0;
            for (int i = 0; i < logos.Count && !stale; i++)
                stale = logos[i] == null || !logos[i].gameObject.activeInHierarchy;

            if (stale)
            {
                // GameObject.Find follows only the first object of each name, which can be a hidden copy
                // of the page. Walk every active object along the path instead.
                logos.Clear();
                string[] parts;
                if (!_pathParts.TryGetValue(path, out parts))
                {
                    parts = path.Split('/');
                    _pathParts[path] = parts;
                }
                if (string.Equals(_titleRoot.name, parts[0], StringComparison.OrdinalIgnoreCase))
                    CollectImages(_titleRoot.transform, parts, 1, logos);
            }

            for (int i = 0; i < logos.Count; i++)
                ApplyReplacement(logos[i], "logo.png");
        }

        private static void CollectImages(Transform node, string[] parts, int depth, List<Image> found)
        {
            if (depth == parts.Length)
            {
                Image image = node.GetComponent<Image>();
                if (image != null)
                    found.Add(image);
                return;
            }

            int count = node.childCount;
            for (int i = 0; i < count; i++)
            {
                Transform child = node.GetChild(i);
                if (child.gameObject.activeSelf && string.Equals(child.name, parts[depth], StringComparison.OrdinalIgnoreCase))
                    CollectImages(child, parts, depth + 1, found);
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextScan)
                return;

            float interval = Plugin.ScanInterval == null ? 2f : Plugin.ScanInterval.Value;
            _nextScan = Time.unscaledTime + Math.Max(0.5f, interval);

            // The four title logos are swapped by ReplaceTitleLogos. Searching every UI image in the
            // game is only needed for the diagnostics log or for targets given by name rather than by
            // a TitleScreenUI path. It used to run every 2 seconds during play and caused the lag.
            if (NeedsScan())
                ScanImages();
        }

        private static bool NeedsScan()
        {
            return Plugin.LogImages.Value
                || !string.IsNullOrWhiteSpace(Plugin.BackgroundTarget.Value)
                || NeedsScan(Plugin.LogoTarget.Value)
                || NeedsScan(Plugin.LoadingLogoTarget.Value)
                || NeedsScan(Plugin.ReadyLogoTarget.Value)
                || NeedsScan(Plugin.SwitchAccountLogoTarget.Value);
        }

        private static bool NeedsScan(string target)
        {
            return !string.IsNullOrWhiteSpace(target) && !target.StartsWith("TitleScreenUI/", StringComparison.Ordinal);
        }

        private void ScanImages()
        {
            try
            {
                Image[] images = Resources.FindObjectsOfTypeAll<Image>();
                for (int i = 0; i < images.Length; i++)
                {
                    Image image = images[i];
                    if (image == null || image.gameObject == null || !image.gameObject.activeInHierarchy || !image.gameObject.scene.IsValid())
                        continue;

                    LogImageOnce(image.gameObject, image.GetInstanceID(), "Image", image.sprite == null ? "<no sprite>" : image.sprite.name);
                    string path = null;
                    TryReplace(image, "logo.png", Plugin.LogoTarget.Value, true, ref path);
                    TryReplace(image, "logo.png", Plugin.LoadingLogoTarget.Value, true, ref path);
                    TryReplace(image, "logo.png", Plugin.ReadyLogoTarget.Value, true, ref path);
                    TryReplace(image, "logo.png", Plugin.SwitchAccountLogoTarget.Value, true, ref path);
                    TryReplace(image, "background.png", Plugin.BackgroundTarget.Value, true, ref path);
                }

                RawImage[] rawImages = Resources.FindObjectsOfTypeAll<RawImage>();
                for (int i = 0; i < rawImages.Length; i++)
                {
                    RawImage image = rawImages[i];
                    if (image == null || image.gameObject == null || !image.gameObject.activeInHierarchy || !image.gameObject.scene.IsValid())
                        continue;

                    LogImageOnce(image.gameObject, image.GetInstanceID(), "RawImage", image.texture == null ? "<no texture>" : image.texture.name);
                    string path = null;
                    TryReplace(image, "logo.png", Plugin.LogoTarget.Value, false, ref path);
                    TryReplace(image, "background.png", Plugin.BackgroundTarget.Value, false, ref path);
                }
            }
            catch (Exception ex)
            {
                Plugin.PluginLog.LogWarning("UI scan failed: " + ex.Message);
            }
        }

        private void LogImageOnce(GameObject gameObject, int id, string type, string source)
        {
            if (!Plugin.LogImages.Value)
                return;

            if (!_logged.Add(id))
                return;

            Plugin.PluginLog.LogInfo("UI " + type + " scene='" + gameObject.scene.name + "' path='" + GetPath(gameObject.transform) + "' source='" + source + "'");
        }

        private void TryReplace(Graphic graphic, string fileName, string target, bool isImage, ref string path)
        {
            // TitleScreenUI paths are handled by ReplaceTitleLogos before each canvas render.
            if (string.IsNullOrWhiteSpace(target) || isImage && target.StartsWith("TitleScreenUI/", StringComparison.Ordinal))
                return;

            if (!string.Equals(graphic.gameObject.name, target, StringComparison.OrdinalIgnoreCase))
            {
                // Only a path can match here, so build it at most once per image and only when needed.
                if (target.IndexOf('/') < 0)
                    return;
                if (path == null)
                    path = GetPath(graphic.transform);
                if (!string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            ApplyReplacement(graphic, fileName);
        }

        private void ApplyReplacement(Graphic graphic, string fileName)
        {
            Texture2D texture = GetTexture(fileName);
            if (texture == null)
                return;

            Image image = graphic.TryCast<Image>();
            if (image != null)
            {
                Sprite sprite;
                if (!_sprites.TryGetValue(fileName, out sprite))
                {
                    sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                    sprite.name = Path.GetFileNameWithoutExtension(fileName) + "_RecX";
                    _sprites[fileName] = sprite;
                }

                if (image.sprite != sprite)
                {
                    image.sprite = sprite;
                    Plugin.PluginLog.LogInfo("Replaced Image at '" + GetPath(graphic.transform) + "' with " + fileName);
                }
                return;
            }

            RawImage rawImage = graphic.TryCast<RawImage>();
            if (rawImage != null && rawImage.texture != texture)
            {
                rawImage.texture = texture;
                Plugin.PluginLog.LogInfo("Replaced RawImage at '" + GetPath(graphic.transform) + "' with " + fileName);
            }
        }

        private Texture2D GetTexture(string fileName)
        {
            Texture2D cached;
            if (_textures.TryGetValue(fileName, out cached))
                return cached;

            string path = Path.Combine(Plugin.PluginDirectory, fileName);
            if (!File.Exists(path))
                return null;

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, bytes, false))
                {
                    Plugin.PluginLog.LogWarning("Could not decode " + path + " as an image.");
                    UnityEngine.Object.Destroy(texture);
                    return null;
                }

                texture.name = Path.GetFileNameWithoutExtension(fileName) + "_RecX";
                _textures[fileName] = texture;
                Plugin.PluginLog.LogInfo("Loaded replacement image " + path + " (" + texture.width + "x" + texture.height + ")");
                return texture;
            }
            catch (Exception ex)
            {
                Plugin.PluginLog.LogWarning("Could not load " + path + ": " + ex.Message);
                return null;
            }
        }

        private static string GetPath(Transform transform)
        {
            string path = transform.name;
            Transform parent = transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }
            return path;
        }
    }
}
