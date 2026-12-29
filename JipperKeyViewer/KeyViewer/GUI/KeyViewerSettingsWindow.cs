using System;
using System.Collections;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using UnityEngine;
using UnityEngine.UI;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private const int SettingsWindowId = 0x4a4b56;
        private bool launchSettings, restoreHost;
        private float settingsFade;
        private float workspaceProgress = 1f;
        private bool settingsEscapeHeld;
        private RenderTexture settingsBackdrop;
        private RenderTexture floatingBackdrop;
        private Rect floatingBackdropUv;
        private Coroutine backdropCapture;
        private RectTransform inputShield;
        private Rect settingsRect;
        private float settingsScale;
        private bool floating, horizontalTabs;
        private Vector2 settingsPointer, gestureOrigin;
        private Rect gestureRect;
        private bool resizingSettings;
        private int settingsGesture;

        public bool SettingsOpen { get; private set; }
        private SettingsWindowLayout WindowLayout => Settings.WindowLayout ??= new SettingsWindowLayout();

        internal void DrawSettingsLauncher()
        {
            if (Settings == null || SettingsOpen || editorOpen || settingsFade > 0f) return;
            if (GUILayout.Button(I18n.Tr("open_settings"), GUILayout.Height(32f))) launchSettings = true;
        }

        private bool settingsEditingText;

        // Both the loader and fixed-layout capture poll before the window receives KeyDown.
        public void CancelBindingWithEscape()
        {
            settingsEscapeHeld = true;
            SelectedKey = -1;
            changeState = 0;
        }

        // The window handles Escape itself. An editor shortcut or text edit must reach OnGUI
        // before a loader hotkey can end the editing session and discard the undo stack.
        public bool CanToggleSettingsWithKey(KeyCode key, bool control)
        {
            if (SettingsOpen && key == KeyCode.Escape) return false;
            bool functionKey = key >= KeyCode.F1 && key <= KeyCode.F15;
            if (!editorOpen) return !SettingsOpen || !settingsEditingText || functionKey;
            if (fmCaptureNode != null || fmCaptureGhostNode != null) return false;
            if (control || !EditorKeyEndsPointerGesture(key)) return false;
            if (functionKey) return true;
            if (fmEditingText) return false;
            return key != KeyCode.Delete && key != KeyCode.Backspace
                && key != KeyCode.LeftArrow && key != KeyCode.RightArrow
                && key != KeyCode.UpArrow && key != KeyCode.DownArrow;
        }

        public void ToggleSettingsWindow()
        {
            pendingClear = ClearAction.None;
            if (Settings == null) return;
            if (editorOpen)
            {
                CloseFreeMakeEditor();
                return;
            }
            if (SettingsOpen)
            {
                SettingsOpen = false;
                settingsEditingText = false;
                requestedCategory = requestedPage = -1;
                SelectedKey = -1;
                changeState = 0;
                EndSettingsGesture();
                if (settingsFade <= 0f) ReleaseSettingsGraphics();
                SaveSettings();
                return;
            }
            if (Loader.Instance is ISettingsHost host && host.HostOpen)
            {
                host.HostOpen = false;
                restoreHost = true;
            }
            SettingsOpen = true;
            if (settingsBackdrop == null && backdropCapture == null)
                backdropCapture = StartCoroutine(CaptureSettingsBackdrop());
        }

        private void UpdateSettingsWindow()
        {
            if (settingsEscapeHeld && Input.GetKeyUp(KeyCode.Escape)) settingsEscapeHeld = false;
            if (launchSettings)
            {
                launchSettings = false;
                if (!SettingsOpen && (!(Loader.Instance is ISettingsHost parent) || parent.HostOpen))
                    ToggleSettingsWindow();
            }
            if (!SettingsOpen && settingsFade <= 0f)
            {
                if (restoreHost && !Input.GetKey(KeyCode.Escape) && !Input.GetKeyUp(KeyCode.Escape))
                {
                    restoreHost = false;
                    if (Loader.Instance is ISettingsHost host) host.HostOpen = true;
                }
                return;
            }
            if (SettingsOpen && Loader.Instance is ISettingsHost manager && manager.HostOpen)
            {
                restoreHost = false;
                if (editorOpen) CloseFreeMakeEditor();
                ToggleSettingsWindow();
            }
            // The capture frame has no UI. Start the entrance on the first visible frame.
            if (SettingsOpen && backdropCapture != null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            settingsFade = KeyViewerUiTheme.AdvanceMotion(settingsFade, SettingsOpen, dt, SettingsOpen ? 0.18f : 0.14f);
            if (settingsFade <= 0f && !SettingsOpen) ReleaseSettingsGraphics();
            if (!SettingsOpen) return;
            workspaceProgress = KeyViewerUiTheme.AdvanceMotion(workspaceProgress, true, dt, 0.19f);
            if (editorOpen) AdvanceEditorMotion(dt);
            else AdvanceSettingsNavigationAnimation(dt);
        }

        private IEnumerator CaptureSettingsBackdrop()
        {
            yield return new WaitForEndOfFrame();
            RenderTexture source = null, scratch = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                if (!SettingsOpen) yield break;
                // Older game builds ship different Unity modules. A missing capture API leaves the scrim usable.
                var capture = Type.GetType("UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule")
                    ?.GetMethod("CaptureScreenshotIntoRenderTexture", new[] { typeof(RenderTexture) });
                if (capture == null) yield break;
                source = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                capture.Invoke(null, new object[] { source });
                float factor = Mathf.Min(1f, 128f / source.height, 384f / source.width);
                int width = Mathf.Max(1, Mathf.RoundToInt(source.width * factor));
                int height = Mathf.Max(1, Mathf.RoundToInt(source.height * factor));
                settingsBackdrop = RenderTexture.GetTemporary(width, height, 0, source.format);
                scratch = RenderTexture.GetTemporary(width, height, 0, source.format);
                source.filterMode = settingsBackdrop.filterMode = scratch.filterMode = FilterMode.Bilinear;
                source.wrapMode = settingsBackdrop.wrapMode = scratch.wrapMode = TextureWrapMode.Clamp;
                bool flip = SystemInfo.graphicsUVStartsAtTop;
                Graphics.Blit(source, settingsBackdrop, new Vector2(1f, flip ? -1f : 1f), flip ? Vector2.up : Vector2.zero);
                Vector2 offset = new Vector2(0.5f / width, 0.5f / height);
                for (int i = 0; i < 4; i++)
                {
                    Graphics.Blit(settingsBackdrop, scratch, Vector2.one, offset);
                    Graphics.Blit(scratch, settingsBackdrop, Vector2.one, -offset);
                }
            }
            catch (Exception ex)
            {
                ReleaseBackdrop();
                Loader.Warning("Settings backdrop: " + ex.GetBaseException().Message);
            }
            finally
            {
                RenderTexture.active = previous;
                if (scratch != null) RenderTexture.ReleaseTemporary(scratch);
                if (source != null) RenderTexture.ReleaseTemporary(source);
                backdropCapture = null;
            }
        }

        private void ReleaseBackdrop()
        {
            ReleaseFloatingBackdrop();
            if (settingsBackdrop != null) RenderTexture.ReleaseTemporary(settingsBackdrop);
            settingsBackdrop = null;
        }

        private void ReleaseFloatingBackdrop()
        {
            if (floatingBackdrop != null) RenderTexture.ReleaseTemporary(floatingBackdrop);
            floatingBackdrop = null;
            floatingBackdropUv = default;
        }

        // A custom UV rectangle bypasses IMGUI's rounded clipping. Cache the relevant part of
        // the blurred frame so both the glass and its tint can use exactly the same rounded mask.
        private void DrawFloatingBackdrop(Rect bounds)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (settingsBackdrop != null)
            {
                float xScale = settingsScale / Screen.width;
                float yScale = settingsScale / Screen.height;
                Rect uv = new Rect(bounds.x * xScale, 1f - bounds.yMax * yScale,
                    bounds.width * xScale, bounds.height * yScale);
                if (uv != floatingBackdropUv || floatingBackdrop == null)
                {
                    int width = Mathf.Max(1, Mathf.CeilToInt(uv.width * settingsBackdrop.width));
                    int height = Mathf.Max(1, Mathf.CeilToInt(uv.height * settingsBackdrop.height));
                    if (floatingBackdrop == null || floatingBackdrop.width != width || floatingBackdrop.height != height)
                    {
                        ReleaseFloatingBackdrop();
                        floatingBackdrop = RenderTexture.GetTemporary(width, height, 0, settingsBackdrop.format);
                        floatingBackdrop.filterMode = FilterMode.Bilinear;
                        floatingBackdrop.wrapMode = TextureWrapMode.Clamp;
                    }
                    RenderTexture previous = RenderTexture.active;
                    try
                    {
                        Graphics.Blit(settingsBackdrop, floatingBackdrop, uv.size, uv.position);
                        floatingBackdropUv = uv;
                    }
                    finally { RenderTexture.active = previous; }
                }
            }
            KeyViewerUiTheme.DrawGlass(bounds, floatingBackdrop);
        }

        private void ReleaseSettingsGraphics()
        {
            if (backdropCapture != null) StopCoroutine(backdropCapture);
            backdropCapture = null;
            ReleaseBackdrop();
            workspaceProgress = 1f;
            if (inputShield != null)
            {
                var root = inputShield.parent.gameObject;
                root.SetActive(false);
                Destroy(root);
                inputShield = null;
            }
            if (ReferenceEquals(instance, this)) KeyViewerUiTheme.ResetInteractions();
        }

        private void ReleaseSettingsWindow()
        {
            pendingClear = ClearAction.None;
            fmSectionMenuOpen = false;
            if (restoreHost && ReferenceEquals(instance, this) && Loader.Instance is ISettingsHost parent)
                parent.HostOpen = true;
            launchSettings = SettingsOpen = restoreHost = false;
            settingsEditingText = false;
            editorOpen = false;
            settingsEscapeHeld = false;
            settingsFade = 0f;
            EndSettingsGesture();
            ReleaseSettingsGraphics();
        }

        private void ShieldSettingsInput(Rect bounds)
        {
            if (inputShield == null)
            {
                var root = new GameObject("JKV Settings Input", typeof(Canvas), typeof(GraphicRaycaster));
                root.transform.SetParent(transform, false);
                Canvas canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var blocker = new GameObject("Pointer blocker", typeof(Image));
                inputShield = (RectTransform)blocker.transform;
                inputShield.SetParent(root.transform, false);
                inputShield.anchorMin = inputShield.anchorMax = inputShield.pivot = Vector2.up;
                blocker.GetComponent<Image>().color = Color.clear;
            }
            inputShield.anchoredPosition = new Vector2(bounds.x, -bounds.y);
            inputShield.sizeDelta = bounds.size;
        }

        private void DrawSettingsBackdrop(Rect window)
        {
            Rect screen = new Rect(0, 0, Screen.width, Screen.height);
            Rect bounds = floating ? new Rect(window.position * settingsScale, window.size * settingsScale) : screen;
            ShieldSettingsInput(bounds);
            if (Event.current.type != EventType.Repaint || floating) return;
            float fade = Mathf.SmoothStep(0f, 1f, settingsFade);
            if (settingsBackdrop != null)
                GUI.DrawTexture(screen, settingsBackdrop, ScaleMode.StretchToFill, true, 0f, new Color(1f, 1f, 1f, fade), 0f, 0f);
            GUIUtils.DrawRect(screen, new Color(0.078f, 0.082f, 0.098f, fade * (settingsBackdrop != null ? 0.65f : 0.92f)));
        }

        private void PrepareSettingsRect()
        {
            var layout = WindowLayout;
            floating = layout.Floating;
            if (!floating && floatingBackdrop != null) ReleaseFloatingBackdrop();
            horizontalTabs = layout.HorizontalTabs;
            settingsScale = Mathf.Min(Mathf.Clamp(Screen.height / 900f, 0.75f, 1.8f),
                Screen.width / 760f, Screen.height / 540f);
            if (settingsScale <= 0f) return;
            Vector2 viewport = new Vector2(Screen.width, Screen.height) / settingsScale;
            settingsRect = SettingsBounds(viewport, layout);
            if (editorOpen) editorRect = floating ? EditorBounds(viewport, layout.EditorRect) : settingsRect;
        }

        private static int WindowPercent(int value) => value <= 0 ? 100 : Mathf.Clamp(value, 60, 100);

        internal static Rect SettingsBounds(Vector2 viewport, SettingsWindowLayout layout)
        {
            if (!layout.Floating)
            {
                float w = Mathf.Clamp(viewport.x * WindowPercent(layout.WidthPercent) / 100f, 740f, viewport.x);
                float h = Mathf.Clamp(viewport.y * WindowPercent(layout.HeightPercent) / 100f, 520f, viewport.y);
                return new Rect((viewport.x - w) / 2f, (viewport.y - h) / 2f, w, h);
            }
            bool saved = layout.Width > 0 && layout.Height > 0 && IsFiniteFloat(layout.Width) && IsFiniteFloat(layout.Height);
            float width = Mathf.Clamp(saved ? layout.Width : 960f, 740f, viewport.x - 16f);
            float height = Mathf.Clamp(saved ? layout.Height : 590f, 520f, viewport.y - 16f);
            float x = saved && IsFiniteFloat(layout.X) ? layout.X : (viewport.x - width) / 2f;
            float y = saved && IsFiniteFloat(layout.Y) ? layout.Y : (viewport.y - height) / 2f;
            return new Rect(Mathf.Clamp(x, 8f, viewport.x - width - 8f), Mathf.Clamp(y, 8f, viewport.y - height - 8f), width, height);
        }

        public void DrawSettingsWindow()
        {
            if (Settings == null || backdropCapture != null) return;
            if (Event.current.type == EventType.Layout) PrepareSettingsRect();
            if (settingsScale <= 0f) return;
            lastSettingsGuiFrame = Time.frameCount;
            bool editing = editorOpen;
            Rect window = editing ? editorRect : settingsRect;
            DrawSettingsBackdrop(window);
            var matrix = GUI.matrix;
            Color color = GUI.color;
            bool enabled = GUI.enabled;
            var theme = KeyViewerUiTheme.Apply();
            try
            {
                Event e = Event.current;
                if (e.rawType == EventType.KeyUp && e.keyCode == KeyCode.Escape) settingsEscapeHeld = false;
                if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && fmSectionMenuOpen)
                {
                    fmSectionMenuOpen = false;
                    settingsEscapeHeld = true;
                    e.Use();
                }
                if (e.type == EventType.KeyDown && pendingClear != ClearAction.None)
                {
                    pendingClear = ClearAction.None;
                    if (e.keyCode == KeyCode.Escape)
                    {
                        settingsEscapeHeld = true;
                        e.Use();
                    }
                }
                // A moving GUI.Window changes the origin of GUIToScreenPoint under a scaled matrix.
                // Sample in the outer coordinate space so releasing at the same point cannot move it again.
                settingsPointer = e.mousePosition / settingsScale;
                if (settingsGesture != 0) ContinueWindowGesture(e);
                if (editing)
                {
                    if (e.type == EventType.MouseDown) fmHasKeyFocus = window.Contains(settingsPointer);
                    FinishEditorPointerBeforeWindowControls(e);
                }
                float fade = Mathf.SmoothStep(0, 1, settingsFade);
                GUI.matrix = Matrix4x4.Scale(new Vector3(settingsScale, settingsScale, 1f));
                GUI.color = new Color(1f, 1f, 1f, fade);
                GUI.enabled = enabled && SettingsOpen;
                if (floating)
                {
                    KeyViewerUiTheme.DrawWindowShadow(window);
                    DrawFloatingBackdrop(window);
                }
                float reveal = Mathf.SmoothStep(0f, 1f, workspaceProgress);
                // Floating chrome and its resize grip stay attached to the rounded backdrop.
                if (!floating)
                {
                    float rise = (1f - fade) * 18f + (1f - reveal) * 12f;
                    GUI.matrix *= Matrix4x4.Translate(Vector3.up * rise);
                }
                if (editing) GUI.Window(FmWindowId, window, DrawFreeMakeWindow, GUIContent.none, GUIStyle.none);
                else GUI.Window(SettingsWindowId, window, DrawSettingsWindowContents, GUIContent.none, GUIStyle.none);
                if (!editing && SettingsOpen && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                {
                    bool close = !settingsEscapeHeld && SelectedKey < 0;
                    CancelBindingWithEscape();
                    if (close) ToggleSettingsWindow();
                    e.Use();
                }
            }
            finally
            {
                theme.Dispose();
                GUI.enabled = enabled;
                GUI.color = color;
                GUI.matrix = matrix;
            }
        }

        private void ApplyWorkspaceAppearance()
        {
            // GUI.Window establishes its own GUI state, so apply the opacity inside the callback.
            float opacity = Mathf.SmoothStep(0f, 1f, settingsFade) * Mathf.SmoothStep(0f, 1f, workspaceProgress);
            GUI.color = new Color(1f, 1f, 1f, opacity);
            GUI.enabled &= SettingsOpen && opacity > KeyViewerUiTheme.InputRevealThreshold;
        }

        private void HandleSettingsGesture(Rect area, float dragWidth)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            Rect grip = editorOpen ? EditorWindowResizeGrip(area.size) : new Rect(area.xMax - 28f, area.yMax - 28f, 28f, 28f);
            KeyViewerUiTheme.DrawResizeGrip(grip, resizingSettings && settingsGesture != 0);
            if (e.type == EventType.MouseDown && e.button == 0 && GUI.enabled && GUIUtility.hotControl == 0
                && (grip.Contains(e.mousePosition) || new Rect(0, 0, dragWidth, 48f).Contains(e.mousePosition)))
            {
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
                settingsGesture = GUIUtility.hotControl = id;
                gestureRect = editorOpen ? editorRect : settingsRect;
                gestureOrigin = settingsPointer;
                resizingSettings = grip.Contains(e.mousePosition);
                e.Use();
            }
        }

        // GUI.Window can skip the callback when the pointer leaves its old bounds between events.
        // Keep the capture in the outer pass so fast moves and releases reach either workspace.
        private void ContinueWindowGesture(Event e)
        {
            if (GUIUtility.hotControl != settingsGesture || !floating
                || (e.type == EventType.Repaint && !Input.GetMouseButton(0)))
            {
                EndSettingsGesture();
                return;
            }
            EventType motion = EditorPointerEvent(e.type, e.rawType, e.button, 0, Input.GetMouseButton(0));
            if (motion == EventType.Ignore) return;
            Vector2 delta = settingsPointer - gestureOrigin;
            Vector2 viewport = new Vector2(Screen.width, Screen.height) / settingsScale;
            Rect next = gestureRect;
            if (resizingSettings)
            {
                Vector2 available = viewport - next.position - new Vector2(8f, 8f);
                next.size = EditorWindowResizeSize(next.size, delta, available);
                if (!editorOpen) next.width = Mathf.Max(740f, next.width);
            }
            else next.position += delta;
            next.x = Mathf.Clamp(next.x, 8f, viewport.x - next.width - 8f);
            next.y = Mathf.Clamp(next.y, 8f, viewport.y - next.height - 8f);
            if (editorOpen) WindowLayout.EditorRect = next;
            else
            {
                var layout = WindowLayout;
                layout.X = next.x;
                layout.Y = next.y;
                layout.Width = next.width;
                layout.Height = next.height;
            }
            if (motion == EventType.MouseUp) EndSettingsGesture();
            e.Use();
        }

        private void EndSettingsGesture()
        {
            if (settingsGesture == 0) return;
            if (GUIUtility.hotControl == settingsGesture) GUIUtility.hotControl = 0;
            settingsGesture = 0;
            if (SettingsOpen && ReferenceEquals(instance, this)) SaveWindowMetadata();
        }
    }
}
