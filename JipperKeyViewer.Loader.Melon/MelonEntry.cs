// MelonLoader loader entry / MelonLoader 加载器入口
using System;
using System.Collections.Generic;
using System.IO;
using JipperKeyViewer;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(JipperKeyViewer.LoaderMelon.JipperMelonMod), "Jipper Key Viewer", "1.7.3-alpha.2", "HitMargin", null)]

namespace JipperKeyViewer.LoaderMelon
{
    public class JipperMelonMod : MelonMod
    {
        private MelonHandler _handler;
        private bool _initialized;

        private MelonPreferences_Entry<string> _hotkeyEntry;
        private bool _capturingHotkey;
        private readonly Dictionary<GUIStyle, GUIStyle> _settingsTextStyles = new Dictionary<GUIStyle, GUIStyle>();
        private readonly Dictionary<GUIStyle, GUIStyle> _settingsShadowStyles = new Dictionary<GUIStyle, GUIStyle>();

        /// <summary>Window visibility for the rebind-capture gate (IModLoader). / 供改键捕获门控查询的窗口可见性(IModLoader)。</summary>
        internal bool IsSettingsWindowVisible => KeyViewer.KeyViewer.instance != null && KeyViewer.KeyViewer.instance.SettingsOpen;

        /// <summary>Currently configured settings hotkey (None when unset/unparseable). / 当前配置的设置热键(未设置/不可解析时为 None)。</summary>
        internal KeyCode CurrentHotkey =>
            Enum.TryParse(_hotkeyEntry?.Value, true, out KeyCode k) ? k : KeyCode.None;

        public override void OnInitializeMelon()
        {
            // Preference creation can throw (a locked/corrupt MelonPreferences.cfg, a read-only
            // UserData folder). Previously the exception aborted OnInitializeMelon, so _handler was
            // never built and Main.Init never ran — yet OnSceneWasInitialized still called
            // Main.EnableNow(), which then operated with Loader.Instance == null. That is exactly
            // the state that used to resolve every path against the GAME INSTALL FOLDER. Fail
            // loudly and stay OFF instead; the user can see why and fix the prefs file.
            // 偏好创建可能抛异常（MelonPreferences.cfg 被锁/损坏、UserData 目录只读）。此前异常会
            // 中断 OnInitializeMelon，_handler 未建、Main.Init 未跑——而 OnSceneWasInitialized
            // 仍会调 Main.EnableNow()，此时 Loader.Instance 为 null，正是过去会把所有路径解析到
            // **游戏安装目录**的状态。改为明确报错并保持关闭，让用户看得见原因并修好偏好文件。
            try
            {
                var prefs = MelonPreferences.CreateCategory("JipperKeyViewer", "Jipper Key Viewer");
                _hotkeyEntry = prefs.CreateEntry("Hotkey", "F1",
                    "Settings Hotkey", "Key to open/close settings window");
            }
            catch (System.Exception e)
            {
                LoggerInstance.Error($"[JipperKeyViewer] could not read/create MelonPreferences — the mod stays disabled: {e}");
                _hotkeyEntry = null;
                return;
            }

            _handler = new MelonHandler(this);
            Main.Init(_handler);
        }

        public override void OnDeinitializeMelon()
        {
            // MelonLoader does NOT fire OnToggle(false) when a mod is unloaded or reloaded, so
            // without this the DontDestroyOnLoad overlay GameObject survived: it kept drawing, kept
            // running Update, and kept counting presses with no UI left to stop it. Reloading a
            // NEWER DLL then added a SECOND JipperKeyViewer component next to the first — two
            // canvases stacked, two Update loops reading the same physical keys, so every keypress
            // counted twice while the older component kept writing the profile.
            // MelonLoader 卸载或重载 Mod 时**不会**触发 OnToggle(false)，故没有这一句时带
            // DontDestroyOnLoad 的覆盖层会存活：继续绘制、继续跑 Update、继续计数，而界面上已没有
            // 任何东西能关掉它。随后用**新版 DLL** 重载会在旁边多出**第二个** JipperKeyViewer
            // 组件——两层画布叠加、两条 Update 循环读同一批物理按键，于是每次按压计数翻倍，
            // 而旧组件仍在写配置。
            if (Main.IsActiveLoader(_handler)) Main.Shutdown();
            _handler = null;
            _initialized = false;
            _hotkeyEntry = null;
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (!_initialized)
            {
                // Only enable when Init actually ran. If preference creation failed, EnableNow()
                // would bring the mod up with no loader — the state that used to write the mod's
                // files into the game install folder.
                // 仅在 Init 确实跑过时才启用。偏好创建失败时 EnableNow() 会在没有加载器的情况下
                // 启动 Mod——正是过去会把 Mod 文件写进游戏安装目录的状态。
                if (!Main.IsActiveLoader(_handler)) return;
                // Latch AFTER a SUCCESSFUL enable, not before. EnableKeyViewer swallows its own
                // build failures into a logged clean-retry state, and Melon has no OnToggle to
                // retry with — so a latch set before the call made a transient first-scene
                // failure permanent: the mod stayed off for the whole session. EnableNow now
                // reports whether the overlay is alive; a failed attempt leaves the latch open
                // and the NEXT scene transition retries — the same recoverable direction the
                // catch documents. A scene switch is the natural retry point because these
                // failures are exactly the "game systems not ready during the loading screen"
                // kind that a later scene fixes. / 闩锁在**成功**启用之后才置位，而非之前。
                // EnableKeyViewer 会把构建失败吞成「已记日志的干净重试状态」，而 Melon 没有
                // OnToggle 可重试——先置闩会让一次瞬态的首场景失败变成**永久**：整个会话 Mod
                // 保持关闭。EnableNow 现在报告覆盖层是否存活；失败的尝试让闩锁保持打开，下一次
                // 场景切换即重试——与其 catch 记载的可恢复方向一致。场景切换正是自然的重试点：
                // 这类失败多为「加载场景期间游戏系统尚未就绪」，后续场景能自愈。
                if (Main.EnableNow()) _initialized = true;
                else Loader.Warning("KeyViewer: first-scene enable failed, will retry on the next scene");
            }
        }

        public override void OnUpdate()
        {
            // Init nulls this when preference creation fails (the mod stays disabled). MelonLoader
            // still calls OnUpdate every frame regardless, so without this guard the disabled state
            // produced a NullReferenceException 60+ times a second — burying the one real error
            // line under thousands of stack traces, and making "stays disabled" look like "spams
            // errors". / Init 在偏好创建失败时把它置 null（Mod 保持关闭）。MelonLoader 无论如何都
            // 每帧调 OnUpdate，故无此守卫时"保持关闭"的状态每秒产生 60+ 次 NullReferenceException
            // ——真正的那行错误会被上千条堆栈淹没，让"保持关闭"看起来像"疯狂报错"。
            if (_hotkeyEntry == null || !Main.IsActiveLoader(_handler)) return;

            if (_capturingHotkey && (!IsSettingsWindowVisible || !Application.isFocused)) _capturingHotkey = false;
            if (_capturingHotkey)
            {
                if (Input.anyKeyDown)
                {
                    // Clear the capture BEFORE doing anything that can throw. MelonPreferences
                    // .Save() is exactly what throws when the cfg file is locked or corrupt — and
                    // because `_capturingHotkey = false` sat AFTER it, the capture latched forever:
                    // OnUpdate returned early every frame, so the settings hotkey stopped responding
                    // entirely and the user could no longer close the window by keyboard.
                    // 在做任何可能抛异常的事情**之前**先清捕获态。MelonPreferences.Save() 恰是
                    // cfg 被锁/损坏时会抛的那一个——而 `_capturingHotkey = false` 原本在它**之后**，
                    // 于是捕获态永久卡住：OnUpdate 每帧提前返回，设置热键彻底失灵，用户再也无法用
                    // 键盘关窗。
                    _capturingHotkey = false;
                    KeyCode captured = ReadPressedKey();
                    if (captured == KeyCode.Escape)
                    {
                        KeyViewer.KeyViewer.instance.CancelBindingWithEscape();
                        return;
                    }
                    if (captured != KeyCode.None)
                    {
                        try
                        {
                            _hotkeyEntry.Value = captured.ToString();
                            MelonPreferences.Save();
                        }
                        catch (System.Exception e)
                        {
                            LoggerInstance.Error($"[JipperKeyViewer] could not save the settings hotkey: {e.Message}");
                        }
                    }
                }
                return;
            }

            // Cache the parsed hotkey and only re-parse when the stored STRING actually changed.
            // This runs every frame for every MelonLoader user, and Enum.TryParse scans ~500
            // KeyCode names with OrdinalIgnoreCase comparisons — pure waste to rediscover an
            // unchanged value 60 times a second. / 缓存解析后的热键，仅在存储**字符串**真的变化时
            // 才重新解析。该方法对每个 MelonLoader 用户每帧都跑，而 Enum.TryParse 会对约 500 个
            // KeyCode 名字做 OrdinalIgnoreCase 比较——每秒 60 次重新发现一个没变的值，纯属浪费。
            string keyName = _hotkeyEntry.Value;
            if (string.IsNullOrEmpty(keyName)) return;
            if (!string.Equals(keyName, _hotkeyParsedFrom, System.StringComparison.Ordinal))
            {
                _hotkeyParsedFrom = keyName;
                _hotkeyKey = Enum.TryParse(keyName, true, out KeyCode parsed) ? parsed : KeyCode.None;
            }
            if (_hotkeyKey != KeyCode.None && Input.GetKeyDown(_hotkeyKey))
                ToggleSettings();
        }

        private string _hotkeyParsedFrom;
        private KeyCode _hotkeyKey = KeyCode.None;

        private static KeyCode ReadPressedKey()
        {
            // Enum.GetValues allocates a fresh ~500-element array on every capture; KeyViewer's
            // static AllKeyCodes is the same set, already built once, without the joystick axes.
            // Enum.GetValues 在每次捕获时都会分配一个约 500 元素的数组；KeyViewer 的静态
            // AllKeyCodes 是同一集合，只构建一次，且不含摇杆轴。
            KeyCode[] all = global::JipperKeyViewer.KeyViewer.KeyViewer.AllKeyCodes;
            if (all != null)
            {
                foreach (KeyCode k in all)
                {
                    if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) continue;
                    if (Input.GetKeyDown(k)) return k;
                }
                return KeyCode.None;
            }
            foreach (KeyCode k in System.Enum.GetValues(typeof(KeyCode)))
            {
                if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) continue;
                if (Input.GetKeyDown(k)) return k;
            }
            return KeyCode.None;
        }

        internal void DrawHotkeySettings()
        {
            GUILayout.BeginVertical("box");
            GUILayout.BeginHorizontal();
            DrawShadowLabel("Settings Hotkey / 设置界面热键", GUILayout.MinWidth(200));
            if (_capturingHotkey)
            {
                if (DrawShadowButton("Press a key (Esc cancels) / 按键，Esc 取消", GUILayout.MinWidth(160)))
                    _capturingHotkey = false;
            }
            else
            {
                string cur = string.IsNullOrEmpty(_hotkeyEntry.Value) ? "None" : _hotkeyEntry.Value;
                if (DrawShadowButton(cur, GUILayout.MinWidth(160)))
                {
                    GUIUtility.keyboardControl = 0;
                    _capturingHotkey = true;
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private void DrawShadowLabel(string text, params GUILayoutOption[] options)
        {
            var content = new GUIContent(text ?? string.Empty);
            GUIStyle style = GUI.skin.label;
            Rect rect = GUILayoutUtility.GetRect(content, style, options);
            DrawShadowedText(rect, content, style, false);
            GUI.Label(rect, content, GetTextOnlyStyle(style));
        }

        private bool DrawShadowButton(string text, params GUILayoutOption[] options)
        {
            var content = new GUIContent(text ?? string.Empty);
            GUIStyle style = GUI.skin.button;
            Rect rect = GUILayoutUtility.GetRect(content, style, options);
            bool clicked = GUI.Button(rect, GUIContent.none, style);
            if (Event.current.type == EventType.Repaint)
            {
                bool hover = GUI.enabled && rect.Contains(Event.current.mousePosition);
                DrawShadowedText(rect, content, style, hover);
                GetTextOnlyStyle(style).Draw(rect, content, hover, false, false, false);
            }
            return clicked;
        }

        private void DrawShadowedText(Rect rect, GUIContent content, GUIStyle style, bool hover)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(content.text)) return;
            if (!_settingsShadowStyles.TryGetValue(style, out GUIStyle shadow))
            {
                shadow = GetTextOnlyStyle(style);
                shadow = new GUIStyle(shadow);
                Color shade = new Color(0f, 0f, 0f, 0.32f);
                shadow.normal.textColor = shadow.hover.textColor = shadow.active.textColor = shadow.focused.textColor = shade;
                shadow.onNormal.textColor = shadow.onHover.textColor = shadow.onActive.textColor = shadow.onFocused.textColor = shade;
                _settingsShadowStyles.Add(style, shadow);
            }
            Rect offset = new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height);
            shadow.Draw(offset, content, hover, false, false, false);
        }

        private GUIStyle GetTextOnlyStyle(GUIStyle style)
        {
            if (!_settingsTextStyles.TryGetValue(style, out GUIStyle textOnly))
            {
                textOnly = new GUIStyle(style);
                textOnly.normal.background = textOnly.hover.background = textOnly.active.background = textOnly.focused.background = null;
                textOnly.onNormal.background = textOnly.onHover.background = textOnly.onActive.background = textOnly.onFocused.background = null;
                _settingsTextStyles.Add(style, textOnly);
            }
            return textOnly;
        }

        public override void OnApplicationQuit()
        {
            if (!Main.IsActiveLoader(_handler)) return;
            var kv = KeyViewer.KeyViewer.instance;
            if (kv != null) kv.SaveSettings();
        }

        private void ToggleSettings()
        {
            var viewer = KeyViewer.KeyViewer.instance;
            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (viewer != null && viewer.CanToggleSettingsWithKey(_hotkeyKey, control))
                viewer.ToggleSettingsWindow();
        }
    }

    class MelonHandler : IModLoader
    {
        readonly string _modPath;
        readonly JipperMelonMod _mod;

        public string ModPath => _modPath;

        public bool IsSettingsWindowVisible => _mod.IsSettingsWindowVisible;

        public KeyCode SettingsHotkey => _mod.CurrentHotkey;

        public event Action<float> OnUpdate { add { } remove { } }
        public event Action<bool> OnToggle { add { } remove { } }
        public event Action OnGUI { add { } remove { } }
        public event Action OnSaveGUI { add { } remove { } }

        public void DrawExtraSettings() => _mod.DrawHotkeySettings();

        public MelonHandler(JipperMelonMod mod)
        {
            _mod = mod;
            // NO "." fallback. ResolveModPath ACCEPTS "." (Directory.Exists(".") is true), so
            // passing it down would land config/, assets/, CustomImages/, Packages/… in the game
            // install directory — exactly the failure round 40 documented and banned. A
            // byte-array-loaded assembly reports Location == "" and GetDirectoryName then yields
            // ""/null, or can throw outright; every such case becomes null so ResolveModPath runs
            // its LOGGED fallback policy (persistent data → temp) instead of guessing silently.
            // 绝不兜底 "."。ResolveModPath **接受** "."（Directory.Exists(".") 为真），把它传下去
            // 会让 config/、assets/、CustomImages/、Packages/… 全部落进游戏安装目录——正是第 40 轮
            // 记录并明令禁止的故障。字节加载的程序集 Location 为空串，GetDirectoryName 会得到
            // ""/null，甚至可能直接抛异常；这些情况一律归一成 null，让 ResolveModPath 走**带日志**
            // 的兜底策略（持久化路径 → 临时目录），而不是静默猜一个目录。
            string dir = null;
            try
            {
                string loc = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(loc)) dir = Path.GetDirectoryName(loc);
            }
            catch (Exception) { dir = null; }
            _modPath = string.IsNullOrEmpty(dir) ? null : dir;
        }

        public void Log(string msg)     => MelonLogger.Msg(msg);
        public void Warning(string msg) => MelonLogger.Warning(msg);
        public void Error(string msg)   => MelonLogger.Error(msg);
    }
}
