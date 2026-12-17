// DM Note JSON preset import / DM Note JSON 预设导入
// The importer is intentionally independent from Quartz's GPL implementation: it reads the
// documented DmNote field vocabulary, maps it onto FreeMake FmNode data, and creates a NEW
// profile. Graph/knob/embedded-asset payloads are reported and skipped in this first phase.
// 导入器独立实现：只读取 DmNote 的字段词汇，映射到 FreeMake 的 FmNode，并始终创建新 Profile。
// 第一阶段会报告并跳过 graph/knob/嵌入资源，不复制 Quartz 的实现。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private const long MaxDmNotePresetBytes = 64L * 1024L * 1024L;
        private const string DmNotePresetDirectoryName = "DmNotePresets";
        /// <summary>Hard cap on imported elements. A 64 MB JSON can describe hundreds of thousands
        /// of nodes; each FmNode carries several float[4] arrays, so the parse would spike the Mono
        /// heap before the per-group layout is built. / 在分组前限制总元素数，避免一个 64MB
        /// 预设在解析时创建数十万个节点及其颜色数组。</summary>
        private const int MaxDmNoteElements = 4096;

        /// <summary>Deduplicated warning collector: a preset with 10 000 unsupported panels used to
        /// append 10 000 identical strings, all of which were then joined into the UI message.
        /// 警告去重收集器：曾出现上万个相同警告字符串全部拼进提示文本。</summary>
        internal sealed class DmNoteWarnings
        {
            private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            private readonly List<string> ordered = new List<string>();
            public int Count => ordered.Count;
            public IEnumerable<string> Items => ordered;
            public void Add(string message)
            {
                if (string.IsNullOrEmpty(message) || !seen.Add(message)) return;
                ordered.Add(message);
            }
        }

        /// <summary>Parsed DmNote data before it is turned into a new profile. / 转为新 Profile 前的解析结果。</summary>
        internal sealed class DmNoteImportDocument
        {
            public readonly List<FmNode> Nodes = new List<FmNode>();
            public readonly List<FmLayerGroup> Groups = new List<FmLayerGroup>();
            public readonly DmNoteWarnings Warnings = new DmNoteWarnings();
            public string Tab = "default";
            public bool NoteEnabled = true;
            public float NoteSpeed;
            public float NoteEntryFade;
            public float NoteExitFade;
            public bool NoteReverse;
            /// <summary>noteSettings.trackHeight — how far a note travels, in the preset's own
            /// units. It is the rain HEIGHT: every per-node noteHeight in the real preset is null,
            /// so nothing carried it and the imported layout silently used the global default
            /// instead. The preset's geometry (60px keys, dx/dy on the same grid) is in the same
            /// unit, so the mapping is 1:1. / noteSettings.trackHeight——音符下落距离，单位与预设
            /// 自身一致。真实预设里每个节点的 noteHeight 都是 null，没有任何东西携带它，于是导入后
            /// 静默改用全局默认值。预设几何（60px 键、同网格的 dx/dy）同单位，故按 1:1 映射。
            /// </summary>
            public float NoteTrackHeight;
            public readonly Dictionary<FmNode, string> IconClasses = new Dictionary<FmNode, string>();

            /// <summary>Parsed companion or embedded stylesheet; empty when neither was supplied.</summary>
            public DmNoteCssTheme CssTheme = new DmNoteCssTheme();
            public bool UseCustomCss = true;
            public bool HasStylesheet;
            /// <summary>Current-tab override, a companion filename, or the embedded global sheet.</summary>
            public string CssSource = "embedded";
            public bool CustomJsEnabled;
        }

        /// <summary>Profile name free in BOTH the profile list and on disk. MakeUniqueProfileName
        /// only knows the in-memory list, so an orphan file left by an earlier failed import could
        /// still collide and abort the import with "profile target already exists".
        /// Profile 名需同时避开内存列表与磁盘文件：仅查列表时，早前失败导入留下的孤儿文件会撞名。
        /// </summary>
        private string MakeUniqueDmNoteProfileName(string baseName)
        {
            string clean = SanitizeFileName(string.IsNullOrWhiteSpace(baseName) ? "DmNote" : baseName.Trim());
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Settings.ProfileNames != null)
                foreach (string p in Settings.ProfileNames)
                    if (!string.IsNullOrWhiteSpace(p)) used.Add(SanitizeFileName(p));
            if (!used.Contains(clean) && !File.Exists(GetProfilePath(clean))) return clean;
            for (int i = 2; i < 1000; i++)
            {
                string candidate = clean + " (" + i.ToString(CultureInfo.InvariantCulture) + ")";
                if (!used.Contains(candidate) && !File.Exists(GetProfilePath(candidate))) return candidate;
            }
            return clean + " (" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>Files offered by the DM Note import list. / DM Note 导入列表中的文件。</summary>
        internal List<string> ListDmNotePresetFiles()
        {
            try
            {
                string dir = DmNotePresetDirectory;
                if (!Directory.Exists(dir)) return new List<string>();
                return Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly)
                    .Where(f => new FileInfo(f).Length <= MaxDmNotePresetBytes)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: cannot list DM Note presets: {e.Message}");
                return new List<string>();
            }
        }

        internal string DmNotePresetDirectory => Path.Combine(Loader.ResolveModPath(), DmNotePresetDirectoryName);

        /// <summary>Import one DmNote JSON file as a new FreeMake profile. The current profile is
        /// saved first and is never overwritten. / 将一个 DmNote JSON 导入为新的 FreeMake Profile，
        /// 当前 Profile 会先保存且绝不被覆盖。</summary>
        internal bool ImportDmNotePresetFile(string filePath, out string message)
        {
            message = "";
            try
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                {
                    message = I18n.Tr("dmnote_import_missing");
                    return false;
                }
                long length = new FileInfo(filePath).Length;
                if (length <= 0 || length > MaxDmNotePresetBytes)
                {
                    message = I18n.Tr("dmnote_import_too_large");
                    return false;
                }

                string json = File.ReadAllText(filePath);
                if (!TryParseDmNoteJson(json, out DmNoteImportDocument document, out string parseError, filePath))
                {
                    message = I18n.Tr("dmnote_import_invalid") + " " + parseError;
                    return false;
                }
                if (document.Nodes.Count == 0)
                {
                    message = I18n.Tr("dmnote_import_empty");
                    return false;
                }

                // No staging or publication is allowed until the outgoing document can be saved.
                SaveCurrentProfile();
                using var transaction = new PackageImportTransaction();
                if (document.HasStylesheet)
                    document.Warnings.Add(I18n.Tr("dmnote_css_applied") + " " + document.CssSource);
                if (document.UseCustomCss && document.CssTheme.HasAny)
                    StageDmNoteIcons(document, transaction);
                if (document.CustomJsEnabled) document.Warnings.Add(I18n.Tr("dmnote_js_plugins"));
                ProfileData imported = JsonConvert.DeserializeObject<ProfileData>(
                    JsonConvert.SerializeObject(Settings.Data, ProfileData.ProfileSerializer),
                    ProfileData.ProfileSerializer);
                if (imported == null) throw new InvalidDataException("profile clone failed");

                string baseName = Path.GetFileNameWithoutExtension(filePath);
                if (string.IsNullOrWhiteSpace(baseName)) baseName = "DmNote";
                string profileName = MakeUniqueDmNoteProfileName(baseName);
                imported.KeyViewerStyle = KeyviewerStyle.Custom;
                imported.EnableRainEffect = document.NoteEnabled;
                imported.EnableRainForRow1 = imported.EnableRainForRow2 = imported.EnableRainForRow3 = true;
                // Use DmNote defaults for omitted fields in a single-tab export, not the
                // arbitrary donor profile. Per-node overrides below preserve lengths up to 500px.
                imported.RainEntryFadePx = Mathf.Min(document.NoteEntryFade, 200f);
                imported.EnableRainGradient = document.NoteExitFade > 0f;
                imported.EnableRainFade = false; // DM Note retains the released body until it leaves the track.
                imported.RainFadePx = Mathf.Min(document.NoteExitFade, 200f);
                float height = document.NoteTrackHeight;
                imported.RainHeightRow1 = imported.RainHeightRow2 = imported.RainHeightRow3 = height;
                imported.GhostRainHeightRow1 = imported.GhostRainHeightRow2 = imported.GhostRainHeightRow3 = height;
                // DmNote stores px/s; the FreeMake motion model divides the stored speed by 300 per ms.
                float speed = document.NoteSpeed * 0.3f;
                imported.RainSpeedRow1 = imported.RainSpeedRow2 = imported.RainSpeedRow3 = speed;
                imported.GhostRainSpeedRow1 = imported.GhostRainSpeedRow2 = imported.GhostRainSpeedRow3 = speed;
                // A DmNote preset carries its own per-node counts, but the fixed-layout counter
                // arrays belong to the profile we cloned from. Carrying them over would import an
                // unrelated profile's Total/KPS history into the new layout. / 预设自带每节点计数，
                // 但固定布局的计数数组属于被克隆的配置——继承过来会把无关配置的统计带进新布局。
                imported.Count = new int[MaxKeySlots];
                imported.TotalCount = (int)Math.Min(int.MaxValue,
                    document.Nodes.Where(ContributesCustomTotal).Sum(node => (long)node.Count));
                imported.FixedLayoutTotalBeforeCustom = 0;
                imported.FixedUnslottedCountAtLimit = null;
                imported.CustomNodes = document.Nodes;
                imported.CustomNodeNextId = document.Nodes.Max(n => n.Id) + 1;
                imported.LayerGroups = document.Groups;
                imported.LayerGroupNextId = document.Groups.Count + 1;
                if (!imported.EnablePressAnimation && document.Nodes.Any(n => n.UseCustomPressAnim && n.PressAnimScale != 1f))
                {
                    imported.EnablePressAnimation = true;
                    foreach (FmNode node in document.Nodes) node.PressAnimEnabled = node.UseCustomPressAnim;
                }
                // Stamp the constant, NOT the session's meta version. A newborn profile is by
                // definition written in THIS build's shape; inside a migration-rollback window
                // Settings.Version is deliberately held LOW (2..5, so a failed batch migration can
                // retry), and a profile stamped with it would be born DataVersion<6 while carrying
                // the current profile's ALREADY-FLIPPED FullKpsPosition — LoadProfile's lazy
                // v5→v6 flip would then fire on it a second time and mirror the panels, persisted
                // by the following save. KeyViewerSettings.CurrentVersion is the schema this
                // document actually uses. / 盖常量，而不是会话的 meta 版本。新生配置按定义就是
                // **本构建**的形态；迁移回滚窗口内 Settings.Version 会被刻意压低（2..5，好让失败
                // 的批量迁移得以重试），用它盖章的配置会生来 DataVersion<6，却继承着当前配置
                // **已经翻转过**的 FullKpsPosition——LoadProfile 的惰性 v5→v6 翻转就会在其上
                // 二次触发，把面板镜像翻转并被随后的保存落盘。KeyViewerSettings.CurrentVersion
                // 才是本文档实际使用的架构版本。
                imported.DataVersion = KeyViewerSettings.CurrentVersion;
                // These nodes are produced by `new FmNode { … }`, so the field initializers ran and
                // every defaulted field already holds its intended value — there is nothing for the
                // legacy FmNode-defaults repair to fix. Stamp it so the repair does not re-derive
                // them on every load.
                //
                // Today it is harmless either way, because the repair early-outs on
                // `LabelScale > 0 && CountScale > 0` and the object initializer never assigns those
                // two. That is a subtle coincidence: a future DmNote field mapping that set
                // LabelScale to 0 (say, from a `noteScale` alias) would make the repair fire and
                // silently reset ~25 fields this importer deliberately set — including the
                // TextOpacity it maps from `noteOpacity` and the CountInTotal it reads at :369.
                // Stating the intent beats relying on that.
                // 这些节点由 `new FmNode { … }` 产生，字段初始化器已跑过，每个带默认值的字段都已持有
                // 其应有值——旧 FmNode 默认值修复无事可修。盖上戳，使它不会在每次加载时重算一遍。
                //
                // 今天两种做法都无害，因为修复会在 `LabelScale > 0 && CountScale > 0` 处早退，而对象
                // 初始化器从不赋这两个值。但那是个微妙的巧合：将来某个 DmNote 字段映射若把
                // LabelScale 设成 0（例如来自 `noteScale` 别名），修复就会触发并静默重置本导入器
                // 刻意设置的约 25 个字段——包括从 `noteOpacity` 映射来的 TextOpacity 与 :369 读到的
                // CountInTotal。把意图写出来，胜过依赖那个巧合。
                imported.NodeDefaultsVersion = ProfileData.NodeTextDefaultsVersion;
                imported.SyncListsToArrays();

                string profilePath = GetProfilePath(profileName);
                // Enter the rollback block only after publishing a file we own. A concurrent
                // same-name file must survive a failed import.
                Directory.CreateDirectory(ProfileDir);
                try
                {
                    transaction.CommitFiles();
                    transaction.CommitProfile(profilePath, JsonConvert.SerializeObject(imported, ProfileData.ProfileSerializer));
                    ActivateImportedProfile(profileName);
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }

                string warningText = document.Warnings.Count == 0
                    ? "" : " " + string.Join("; ", document.Warnings.Items);
                message = string.Format(I18n.Tr("dmnote_import_success"), document.Nodes.Count, profileName);
                if (document.Nodes.Count(n => !n.Hidden) > MaxVisibleCustomKeySlots)
                    message += " " + string.Format(I18n.Tr("dmnote_visible_slot_limit"), MaxVisibleCustomKeySlots);
                message += warningText;
                return true;
            }
            catch (Exception e)
            {
                message = I18n.Tr("dmnote_import_failed") + " " + e.Message;
                Loader.Error("KeyViewer: DM Note import failed: " + e);
                return false;
            }
        }

        /// <summary>Parse one selected tab without mutating profiles or scene state. A preset
        /// path enables read-only discovery of its companion CSS.</summary>
        internal static bool TryParseDmNoteJson(string json, out DmNoteImportDocument document, out string error,
            string presetPath = null)
        {
            document = null;
            error = "";
            try
            {
                if (string.IsNullOrWhiteSpace(json)) throw new FormatException("empty file");
                JObject root = JObject.Parse(json);
                JToken keyTable = root["keyPositions"] ?? root["positions"];
                JToken statTable = root["statPositions"];
                if (keyTable == null && statTable == null)
                    throw new FormatException("no keyPositions/statPositions object");

                var (tab, keyElements, statElements) = SelectDmNoteTab(root, keyTable, statTable);
                var result = new DmNoteImportDocument { Tab = tab };
                ReadDmNoteTrackSettings(result, root);
                result.CustomJsEnabled = ReadBool(root, "useCustomJS", false);
                ReadDmNoteStylesheet(result, root, presetPath);
                if ((keyElements == null || keyElements.Count == 0)
                    && (statElements == null || statElements.Count == 0))
                    throw new FormatException("selected tab has no key or stat elements");
                // Empty or absent stat data is normal. Warn only if a populated table exists
                // but has no entry for the selected tab.
                if ((keyElements == null && HasNonemptyDmNoteTab(keyTable))
                    || (statElements == null && HasNonemptyDmNoteTab(statTable)))
                    result.Warnings.Add(I18n.Tr("dmnote_partial_tab"));

                JArray names = root["keys"] is JObject keyNames
                    ? keyNames[result.Tab] as JArray : null;
                int nextId = 1;
                var localTracks = new HashSet<FmNode>();
                AppendDmNoteElements(result, keyElements, names, false, ref nextId, localTracks);
                // keys[tab] describes keyPositions only. Stat panels carry their own type and text.
                AppendDmNoteElements(result, statElements, null, true, ref nextId, localTracks);
                AssignDmNoteGroups(result, (root["layerGroups"] as JObject)?[result.Tab] as JArray);
                ResolveDmNoteTrackOrigins(result.Nodes, localTracks);
                if (SelectDmNoteTabArray(root["graphPositions"], result.Tab)?.Count > 0)
                    result.Warnings.Add(I18n.Tr("dmnote_skip_graph"));
                if (SelectDmNoteTabArray(root["knobPositions"], result.Tab)?.Count > 0)
                    result.Warnings.Add(I18n.Tr("dmnote_skip_knob"));
                if (SelectDmNoteTabArray(root["spritePositions"], result.Tab)?.Count > 0)
                    result.Warnings.Add(I18n.Tr("dmnote_skip_sprites"));
                if (HasDmNotePayload(root["embeddedLocalFonts"]) || HasDmNotePayload(root["embeddedLocalSounds"]))
                    result.Warnings.Add(I18n.Tr("dmnote_skip_font_sound"));
                if (HasDmNotePayload(root["embeddedLocalImages"]))
                    result.Warnings.Add(I18n.Tr("dmnote_skip_images"));
                if (keyTable == root["positions"] && root["keyPositions"] == null)
                    result.Warnings.Add(I18n.Tr("dmnote_legacy_positions"));
                document = result;
                return true;
            }
            catch (Exception e) when (e is FormatException || e is JsonException || e is InvalidOperationException)
            {
                error = e.Message;
                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        private static bool HasNonemptyDmNoteTab(JToken table)
            => table is JObject tabs && tabs.Properties().Any(p => p.Value is JArray rows && rows.Count != 0);

        private static bool HasDmNotePayload(JToken value)
            => value is JContainer container ? container.HasValues
                : value?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)value);

        private static void ReadDmNoteStylesheet(DmNoteImportDocument result, JObject root, string presetPath)
        {
            JObject tab = (root["tabCssOverrides"] as JObject)?[result.Tab] as JObject;
            result.UseCustomCss = ReadBool(root, "useCustomCSS", true) && ReadBool(tab, "enabled", true);
            if (!result.UseCustomCss) { result.CssSource = "disabled"; return; }
            string content = ReadString(tab, null, "content", "");
            if (!string.IsNullOrWhiteSpace(ReadString(tab, null, "path", "")) && !string.IsNullOrWhiteSpace(content))
                result.CssSource = "tab: " + result.Tab;
            else
            {
                string embedded = ReadString(root["customCSS"] as JObject, null, "content", "");
                content = DmNoteCss.LoadCompanionCss(presetPath, embedded, out result.CssSource);
                if (result.CssSource.StartsWith("oversized companion", StringComparison.Ordinal))
                {
                    result.Warnings.Add("DmNote companion CSS exceeded the 1 Mi-character limit and was ignored");
                    result.CssSource = "embedded";
                }
                else if (result.CssSource == "ambiguous" || result.CssSource == "unreadable")
                {
                    if (result.CssSource == "ambiguous") result.Warnings.Add(I18n.Tr("dmnote_css_ambiguous"));
                    else result.Warnings.Add(I18n.Tr("dmnote_css_unreadable"));
                    result.CssSource = "embedded";
                }
            }
            result.HasStylesheet = !string.IsNullOrWhiteSpace(content);
            result.CssTheme = DmNoteCss.Parse(content);
            foreach (string warning in result.CssTheme.Warnings) result.Warnings.Add(warning);
        }

        private static void ReadDmNoteTrackSettings(DmNoteImportDocument doc, JObject root)
        {
            JObject global = root["noteSettings"] as JObject;
            JObject tab = (root["tabNoteOverrides"] as JObject)?[doc.Tab] as JObject;
            doc.NoteEnabled = ReadBool(root, "noteEffect", true);
            doc.NoteSpeed = Mathf.Clamp(ReadNumber(tab, global, "speed", 400f), 70f, 9999f);
            doc.NoteTrackHeight = Mathf.Clamp(ReadNumber(tab, global, "trackHeight", 300f), 20f, 2000f);
            doc.NoteReverse = ReadBool(tab, global, "reverse", false);
            Vector2 defaults = doc.NoteReverse ? new Vector2(50f, 0f) : new Vector2(0f, 50f);
            Vector2 fades = ReadDmNoteFades(global, doc.NoteReverse, defaults, isTab: false);
            fades = ReadDmNoteFades(tab, doc.NoteReverse, fades, isTab: true);
            doc.NoteEntryFade = fades.x;
            doc.NoteExitFade = fades.y;
            if (ReadBool(tab, global, "delayedNoteEnabled", false) || ReadNumber(tab, global, "keyDisplayDelayMs", 0f) > 0f)
                doc.Warnings.Add(I18n.Tr("dmnote_skip_delays"));
            if (ReadNumber(tab, global, "frameLimit", 0f) > 0f) doc.Warnings.Add(I18n.Tr("dmnote_skip_frame_limit"));
        }

        private static Vector2 ReadDmNoteFades(JObject layer, bool reverse, Vector2 inherited, bool isTab)
        {
            if (layer == null) return inherited;
            string legacy = ReadString(layer, "fadePosition", "");
            if (!string.IsNullOrEmpty(legacy))
            {
                bool migrate = isTab
                    ? !HasAnyToken(layer, null, "fadeTopPx", "fadeBottomPx", "reverseFadeTopPx", "reverseFadeBottomPx")
                    : ReadNumber(layer, null, "fadeTopPx", 50f) == 50f && ReadNumber(layer, null, "fadeBottomPx", 0f) == 0f
                      && ReadNumber(layer, null, "reverseFadeTopPx", 0f) == 0f && ReadNumber(layer, null, "reverseFadeBottomPx", 50f) == 50f;
                if (migrate)
                {
                    switch (legacy)
                    {
                        case "auto": return reverse ? new Vector2(50f, 0f) : new Vector2(0f, 50f);
                        case "top": return new Vector2(0f, 50f);
                        case "bottom": return new Vector2(50f, 0f);
                        case "both": return new Vector2(50f, 50f);
                        case "none": return Vector2.zero;
                    }
                }
            }
            return new Vector2(Mathf.Clamp(ReadNumber(layer, null, reverse ? "reverseFadeBottomPx" : "fadeBottomPx", inherited.x), 0f, 500f),
                Mathf.Clamp(ReadNumber(layer, null, reverse ? "reverseFadeTopPx" : "fadeTopPx", inherited.y), 0f, 500f));
        }

        private static void AssignDmNoteGroups(DmNoteImportDocument document, JArray definitions)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            void Add(string id, string name, bool keepEmpty)
            {
                if (string.IsNullOrWhiteSpace(id) || names.ContainsKey(id)) return;
                names.Add(id, name);
                document.Groups.Add(new FmLayerGroup { Id = id, Name = name, Visible = true, KeepWhenEmpty = keepEmpty });
            }
            if (definitions != null)
                foreach (JObject group in definitions.OfType<JObject>())
                {
                    string id = ReadString(group, null, "id", "");
                    Add(id, ReadString(group, null, "name", id), true);
                }
            if (definitions == null && !document.Nodes.Any(n => !string.IsNullOrEmpty(n.GroupId)))
            {
                // Preserve the familiar tab group for older presets with no group metadata.
                bool split = document.Nodes.Count > CustomKeyNodeCap;
                foreach (FmNode node in document.Nodes)
                    node.GroupId = split && node.NodeType != 0 ? "" : "g1";
                if (document.Nodes.Any(n => n.GroupId == "g1")) Add("g1", document.Tab, false);
            }
            foreach (FmNode node in document.Nodes)
            {
                if (string.IsNullOrWhiteSpace(node.GroupId)) node.GroupId = "";
                else Add(node.GroupId, node.GroupId, false); // Referenced ids without a name are still meaningful.
            }

            int next = 1;
            foreach (var bucket in document.Nodes.GroupBy(n => n.GroupId ?? "", StringComparer.Ordinal))
            {
                string id = bucket.Key;
                string baseName = id.Length == 0 ? document.Tab : names[id];
                int count = 0;
                foreach (FmNode node in bucket)
                {
                    if (count != 0 && count % CustomKeyNodeCap == 0)
                    {
                        do { id = "g" + (next++).ToString(CultureInfo.InvariantCulture); } while (names.ContainsKey(id));
                        Add(id, baseName + " (" + (count / CustomKeyNodeCap + 1) + ")", false);
                    }
                    node.GroupId = id;
                    count++;
                }
            }
        }

        private static void StageDmNoteIcons(DmNoteImportDocument document, PackageImportTransaction transaction)
        {
            if (document.CssTheme.IconSvg.Count == 0) return;
            string imagesRoot = Path.Combine(Loader.ResolveModPath(), "CustomImages");
            var imagePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var icon in document.CssTheme.IconSvg)
            {
                byte[] contents = DmNoteCss.ExtractDataUri(icon.Value, out string extension);
                if (contents == null || contents.Length == 0) continue;
                string source = transaction.StageDmNoteIcon(imagesRoot, icon.Key, extension, contents);
                if (extension == "svg")
                {
                    string png = Path.ChangeExtension(source, "png");
                    string localPng = "dmnote-icons/" + icon.Key + ".png";
                    // A previous import may have produced a broken SVG, but the user's manually
                    // converted PNG is still usable. Prefer a conversion matching the new sibling.
                    if (png != localPng && !File.Exists(GetSafePackageTargetPath(imagesRoot, png))
                        && File.Exists(GetSafePackageTargetPath(imagesRoot, localPng))
                        && IsLegacyDmNoteIcon(GetSafePackageTargetPath(imagesRoot, Path.ChangeExtension(localPng, "svg")), contents))
                        png = localPng;
                    imagePaths[icon.Key] = png;
                    document.Warnings.Add(I18n.Tr("dmnote_css_icons"));
                    if (source != "dmnote-icons/" + icon.Key + ".svg")
                        Loader.Log("KeyViewer: kept the existing icon; staged the decoded SVG at " + source);
                }
                else imagePaths[icon.Key] = source;
            }
            foreach (var binding in document.IconClasses)
            {
                if (!imagePaths.TryGetValue(binding.Value, out string path)) continue;
                binding.Key.DmNoteIconPath = path;
            }
        }

        // A canonical PNG beside somebody else's different SVG belongs to that SVG. Only the
        // exact Base64 text written by the old importer proves a converted PNG is for this glyph.
        private static bool IsLegacyDmNoteIcon(string path, byte[] contents)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != (contents.LongLength + 2) / 3 * 4) return false;
            using (var previous = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(contents)), writable: false))
                return FileMatchesContent(path, previous);
        }

        private static void AppendDmNoteElements(DmNoteImportDocument result, JArray elements, JArray names,
            bool stat, ref int nextId, HashSet<FmNode> localTracks)
        {
            if (elements == null) return;
            List<int> unbound = null;
            for (int i = 0; i < elements.Count; i++)
            {
                if (!(elements[i] is JObject raw)) continue;
                JToken slot = names != null && i < names.Count ? names[i] : null;
                int nodeType = stat ? ResolveDmNoteStatType(raw, result.Warnings) : 0;
                if (stat && nodeType == 0) continue; // unsupported KPS avg/max panels
                FmNode node = BuildDmNoteNode(raw, slot, nodeType, nextId++, result);
                if (node == null) continue;
                result.Nodes.Add(node);
                if (slot != null && slot.Type != JTokenType.Null && node.KeyBind.Length == 0
                    && (slot.Type != JTokenType.String || !string.IsNullOrWhiteSpace((string)slot)))
                    (unbound ??= new List<int>()).Add(i + 1);
                if (!stat && !ReadBool(raw, raw["position"] as JObject, "noteAutoYCorrection", true))
                    localTracks.Add(node);
            }
            if (unbound != null)
                result.Warnings.Add(string.Format(I18n.Tr("dmnote_unbound_slot"), result.Tab, string.Join(", ", unbound)));
        }

        private static void ResolveDmNoteTrackOrigins(List<FmNode> nodes, HashSet<FmNode> localTracks)
        {
            // DM Note's hitline is the top of visible content, including a key's upward offset.
            // Coordinates here are still in DM Note's downward-positive convention.
            float top = float.PositiveInfinity;
            foreach (FmNode node in nodes)
            {
                if (node.Hidden) continue;
                float y = node.NodeType == 0 ? node.Y + Math.Min(0f, node.RainOffsetY) : node.Y;
                top = Math.Min(top, y);
            }
            var rotated = nodes.Any(n => n.NodeType == 0 && !n.Hidden && n.RotationZ != 0f)
                ? DmNoteRotatedTrackShifts(nodes, localTracks, top) : null;
            foreach (FmNode node in nodes)
            {
                if (node.NodeType != 0) continue;
                float lift = 0f;
                if (!localTracks.Contains(node) && !float.IsPositiveInfinity(top))
                {
                    if (node.RotationZ == 0f) lift = node.Y - top;
                    else if (rotated != null) rotated.TryGetValue(node, out lift);
                }
                // Local Y is upward in FreeMake, with its normal origin two pixels above the key.
                node.RainOffsetY = Mathf.Clamp(lift - node.RainOffsetY - 2f, -2000f, 2000f);
            }
        }

        private readonly struct DmNoteTrackStart
        {
            public readonly FmNode Node;
            public readonly float Angle;
            public readonly Vector2 Direction;
            public readonly Vector2 Origin;

            public DmNoteTrackStart(FmNode node, bool local, float top)
            {
                Node = node;
                Angle = -node.RotationZ; // CSS coordinates: Y down, positive angles clockwise.
                float radians = Angle * Mathf.Deg2Rad;
                Direction = new Vector2(Mathf.Sin(radians), -Mathf.Cos(radians));
                float x = Rain.RainSystem.ComputeAlignOffset(node.RainAlignment, node.Width, node.RainWidth);
                var center = new Vector2(node.X + node.Width * .5f, node.Y + node.Height * .5f);
                Origin = Angle == 0f && !local ? new Vector2(node.X + x, top)
                    : center + Direction * (node.Height * .5f)
                        + new Vector2(-Direction.y, Direction.x) * (x - node.Width * .5f);
            }
        }

        // The unrotated keys share the layout's top. Rotated keys share a line only with
        // visible keys facing the same way (DmNote's 0.5° tolerance, including across ±180°).
        private static Dictionary<FmNode, float> DmNoteRotatedTrackShifts(List<FmNode> nodes, HashSet<FmNode> local, float top)
        {
            var starts = nodes.Where(n => n.NodeType == 0 && !n.Hidden)
                .Select(n => new DmNoteTrackStart(n, local.Contains(n), top)).OrderBy(s => s.Angle).ToArray();
            int cut = 0;
            float largestGap = starts[0].Angle + 360f - starts[starts.Length - 1].Angle;
            for (int i = 1; i < starts.Length; i++)
            {
                float gap = starts[i].Angle - starts[i - 1].Angle;
                if (gap > largestGap) { cut = i; largestGap = gap; }
            }
            DmNoteTrackStart At(int i) => starts[(cut + i) % starts.Length];
            float AngleAt(int i) => At(i).Angle + (cut + i >= starts.Length ? 360f : 0f);
            var shifts = new Dictionary<FmNode, float>();
            for (int i = 0; i < starts.Length;)
            {
                int end = i + 1;
                while (end < starts.Length && AngleAt(end) - AngleAt(i) <= .5f) end++;
                float previous = float.NaN, extent = 0f;
                for (int j = i; j < end; j++)
                {
                    var item = At(j);
                    if (item.Angle == 0f || local.Contains(item.Node)) continue;
                    if (item.Angle != previous)
                    {
                        extent = Vector2.Dot(item.Origin, item.Direction);
                        for (int k = i; k < end; k++) extent = Mathf.Max(extent, Vector2.Dot(At(k).Origin, item.Direction));
                        previous = item.Angle;
                    }
                    shifts[item.Node] = extent - Vector2.Dot(item.Origin, item.Direction);
                }
                i = end;
            }
            return shifts;
        }

        private static bool TryReadDmNoteBounds(JObject raw, JObject position, int nodeType, out Rect bounds)
        {
            bounds = default;
            // An absent size can use the format default; a present but unreadable size cannot.
            if (HasUnreadableNumber(raw, position, "dx", "x", "left", "dy", "y", "top",
                    "width", "w", "size", "height", "h")) return false;
            float x = ReadNumber(raw, position, "dx", "x", "left", float.NaN);
            float y = ReadNumber(raw, position, "dy", "y", "top", float.NaN);
            float w = ReadNumber(raw, position, "width", "w", "size", nodeType == 0 ? 60f : 100f);
            float h = ReadNumber(raw, position, "height", "h", "size", nodeType == 0 ? 60f : 30f);
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(w) || !IsFinite(h) || w <= 0f || h <= 0f) return false;
            bounds = new Rect(x, y, Mathf.Clamp(w, 1f, 2000f), Mathf.Clamp(h, 1f, 2000f));
            return true;
        }

        private static FmNode BuildDmNoteNode(JObject raw, JToken slot, int nodeType, int id,
            DmNoteImportDocument result)
        {
            DmNoteWarnings warnings = result.Warnings;
            JObject position = raw["position"] as JObject ?? raw;
            if (!TryReadDmNoteBounds(raw, position, nodeType, out Rect bounds))
            {
                warnings.Add(I18n.Tr("dmnote_skip_geometry"));
                return null;
            }

            FmNode node = new FmNode
            {
                Id = id,
                NodeType = nodeType,
                X = bounds.x,
                Y = bounds.y,
                Width = bounds.width,
                Height = bounds.height,
                Depth = Mathf.Max(0, Mathf.RoundToInt(ReadNumber(raw, position, "z", "zIndex", "layer", id))),
                Count = ReadDmNoteCount(raw, position),
                GhostKey = ResolveDmNoteKeyName(ReadString(raw, position, "ghostKey", "")),
                PressedText = nodeType == 0 ? ReadString(raw, position, "quartzPressedText", "") : "",
                CountInTotal = ReadBool(raw, position, "countInTotal", true),
                PerKeyKps = ReadBool(raw, position, "perKeyKps", false),
                Hidden = ReadBool(raw, position, "hidden", false),
                GroupId = ReadString(raw, position, "groupId", ""),
                StatCountsWholeLayout = nodeType == 1 || nodeType == 2,
                UseDmNoteLayout = true,
                RotationZ = -Mathf.Clamp(ReadNumber(raw, position, "rotation", 0f), -180f, 180f),
                ReverseRainTravel = result.NoteReverse,
                HideLabel = !ReadBool(raw, position, "quartzLabelEnabled", true),
                RainEnabled = ReadBool(raw, position, "noteEffectEnabled", ReadBool(raw, position, "noteEnabled", true)),
                RainRow = Mathf.Clamp((int)ReadNumber(raw, position, "rainRow", "row", 0f), 0, 2),
                RainAlignment = ResolveDmNoteAlign(ReadString(raw, position, "noteAlignment", "center")),
                RainOffsetX = Mathf.Clamp(ReadNumber(raw, position, "noteOffsetX", 0f), -500f, 500f),
                RainOffsetY = Mathf.Clamp(ReadNumber(raw, position, "noteOffsetY", 0f), -500f, 500f),
                FontSize = nodeType == 0 ? 18f : 16f,
                CountFontSize = 16f,
                CountShowWhilePressed = ReadBool(raw, "quartzCounterShowWhilePressed", true),
            };
            string defaultLabel = nodeType == 0 ? ApplyDmNoteKeySlot(node, slot)
                : nodeType == 1 ? "KPS" : "Total";
            node.CustomText = ReadString(raw, position, "displayText", defaultLabel);

            string className = ReadString(raw, position, "className", "");
            if (result.UseCustomCss && result.CssTheme.IconSvg.Count != 0 && nodeType == 0
                && !string.IsNullOrWhiteSpace(className))
            {
                DmNoteCssDeclaration best = default;
                string iconClass = null;
                foreach (string cls in DmNoteCssMapping.ClassNames(className))
                {
                    if (!result.CssTheme.IconMasks.Decls.TryGetValue(cls, out var mask)) continue;
                    // Classes from a single declaration share its image. Break that tie
                    // consistently so reordering className cannot change the stored file path.
                    int rank = mask.CompareTo(best);
                    if (iconClass != null && (rank < 0 || (rank == 0 && string.CompareOrdinal(cls, iconClass) >= 0))) continue;
                    best = mask;
                    iconClass = cls;
                }
                if (iconClass != null) result.IconClasses[node] = iconClass;
            }
            ApplyDmNoteNodeStyles(node, raw, position, DmNoteCssMapping.ForNode(result.CssTheme, className, result.UseCustomCss), warnings);
            ApplyDmNoteRain(node, raw, position, warnings);
            if (nodeType == 0)
            {
                node.UseCustomRainFade = result.NoteExitFade > 200f;
                node.TrailFadeEnabled = result.NoteExitFade > 0f;
                node.TrailFadePx = result.NoteExitFade;
                node.UseCustomRainEntryFade = result.NoteEntryFade > 200f;
                node.TrailEntryFadePx = result.NoteEntryFade;
            }
            JObject counter = ReadDmNoteToken(raw, position, "counter") as JObject;
            node.HideCount = !ReadBool(counter, "enabled", true);
            node.DmNoteCounterOutside = string.Equals(
                ReadString(counter, null, "placement", "inside"), "outside", StringComparison.OrdinalIgnoreCase);
            node.DmNoteCounterOutsideAlign = ReadString(counter, null, "align", "top");
            node.DmNoteCounterOutsideGap = Mathf.Clamp(ReadNumber(counter, null, "gap", 5f), 0f, 500f);
            JObject animation = counter?["animation"] as JObject;
            node.CounterAnimEnabled = !node.HideCount && ReadBool(animation, "enabled", node.CounterAnimEnabled);
            if (animation != null)
            {
                node.CounterAnimScale = Mathf.Clamp(ReadNumber(animation, animation, "scale", 1.1f), 0.25f, 4f);
                node.CounterAnimDurationMs = Mathf.Clamp(ReadNumber(animation, animation, "durationMs", 300f), 1f, 5000f);
                if (animation["bezier"] is JArray bezier && bezier.Count == 4)
                {
                    float[] curve = new float[4];
                    for (int i = 0; i < 4; i++)
                    {
                        try
                        {
                            float value = bezier[i].Value<float>();
                            if (!IsFinite(value)) throw new FormatException();
                            curve[i] = i == 0 || i == 2
                                ? Mathf.Clamp01(value)
                                : Mathf.Clamp(value, -2f, 2f);
                        }
                        catch { curve[i] = i == 0 ? 0.25f : i == 1 ? 0.46f : i == 2 ? 0.45f : 0.94f; }
                    }
                    node.CounterAnimBezier = curve;
                }
            }
            if (HasDmNotePayload(ReadDmNoteToken(raw, position, "inactiveImage"))
                || HasDmNotePayload(ReadDmNoteToken(raw, position, "activeImage")))
                warnings.Add(I18n.Tr("dmnote_skip_images"));
            return node;
        }

        internal static void ApplyDmNoteNodeStyles(FmNode node, JObject raw, JObject position,
            DmNoteCssMapping css, DmNoteWarnings warnings)
        {
            // The upstream renderer promotes panel styles only for useInlineStyles === true.
            // Absent/null flags follow ordinary stylesheet priority, including historical CSS themes.
            bool inline = ReadBool(raw, position, "useInlineStyles", false);
            var counter = ReadDmNoteToken(raw, position, "counter") as JObject;
            float radius = ReadNumber(raw, position, "borderRadius", node.CornerRadius);
            node.CornerRadius = Mathf.Clamp(DmNoteCss.ParsePx(css.Idle.Property("border-radius", "--key-radius", inline), radius), 0f, 100f);
            float size = ReadNumber(raw, position, "fontSize", float.NaN);
            // Legacy presets can explicitly request FreeMake's inherited size using zero.
            string sizeCss = css.Idle.Property("font-size", null, inline && IsFinite(size));
            node.FontSize = Mathf.Clamp(DmNoteCss.ParsePx(sizeCss, IsFinite(size) ? size : node.FontSize), 0f, 400f);
            float counterSize = ReadNumber(counter, null, "fontSize", ReadNumber(raw, position, "counterFontSize", node.CountFontSize));
            node.CountFontSize = Mathf.Clamp(DmNoteCss.ParsePx(css.CounterIdle.Property("font-size", null, inline), counterSize), 0f, 400f);

            ApplyDmNoteColors(node, raw, position, counter, css, inline, warnings);
            ApplyDmNoteFontStyles(node, raw, position, counter, css, inline);
            float scale = ReadNumber(raw, position, "quartzPressScale", float.NaN);
            if (IsFinite(scale))
            {
                node.UseCustomPressAnim = true;
                node.PressAnimScale = Mathf.Clamp(scale, 0.25f, 2f);
            }
            css.ApplyEffects(node, inline, inline && IsFinite(scale));
        }

        private struct DmNotePaint
        {
            public float[] Solid;
            public DmNoteGradient Gradient;
            public bool HasValue => Solid != null || Gradient != null;
        }

        private static DmNotePaint ReadPaint(JObject raw, JObject position, string colorField,
            JObject gradientObject, JObject gradientPosition, string gradientField, bool text, DmNoteWarnings warnings)
        {
            return new DmNotePaint
            {
                Solid = TryReadColor(raw, position, colorField, out Color c) ? DmColorArray(c) : null,
                Gradient = TryReadGradientStops(ReadDmNoteToken(gradientObject, gradientPosition, gradientField) as JObject,
                    gradientField, text, warnings)
            };
        }

        private static void ApplyDmNoteColors(FmNode node, JObject raw, JObject position, JObject counter,
            DmNoteCssMapping css, bool inline, DmNoteWarnings warnings)
        {
            DmNotePaint KeyPaint(string color, string gradient, bool text = false)
                => ReadPaint(raw, position, color, raw, position, gradient, text, warnings);

            var idle = KeyPaint("backgroundColor", "backgroundGradient");
            var active = KeyPaint("activeBackgroundColor", "activeBackgroundGradient");
            if (!active.HasValue) active = idle;
            node.DmNoteIdleTransparent = ReadBool(raw, position, "idleTransparent", false);
            node.DmNoteActiveTransparent = ReadBool(raw, position, "activeTransparent", false);
            if (node.DmNoteIdleTransparent) idle.Solid = TransparentDmNoteColor(idle.Solid);
            if (node.DmNoteActiveTransparent) active.Solid = TransparentDmNoteColor(active.Solid);
            BackgroundCss(ref idle, css.Idle, inline, warnings);
            BackgroundCss(ref active, css.Active, inline, warnings);
            node.Bg = idle.Solid;
            node.BgPressed = active.Solid;
            SetShapeStops(node, idle, active, outline: false);

            idle = KeyPaint("borderColor", "borderGradient");
            active = KeyPaint("activeBorderColor", "activeBorderGradient");
            if (!active.HasValue) active = idle;
            float width = ReadNumber(raw, position, "borderWidth", float.NaN);
            float idleWidth = BorderCss(ref idle, css.Idle, inline, width, warnings);
            float activeWidth = BorderCss(ref active, css.Active, inline, width, warnings);
            // FreeMake has one width. A hidden state uses transparent paint, without hiding
            // the other state's border or falling through to the sprite's default width.
            if (IsFinite(idleWidth) || IsFinite(activeWidth))
                node.BorderThickness = Mathf.Clamp(idleWidth > 0f ? idleWidth : activeWidth > 0f ? activeWidth : 0f, 0f, 20f);
            node.Outline = idle.Solid;
            node.OutlinePressed = active.Solid;
            SetShapeStops(node, idle, active, outline: true);

            idle = KeyPaint("fontColor", "fontGradient", true);
            active = KeyPaint("activeFontColor", "activeFontGradient", true);
            if (!active.HasValue) active = idle;
            TextCss(ref idle, css.Idle, inline, false, warnings);
            TextCss(ref active, css.Active, inline, false, warnings);
            node.TextColor = idle.Solid;
            node.TextColorPressed = active.Solid;
            if (idle.HasValue || active.HasValue) node.TextOpacity = 1f;
            node.UseCustomColor |= node.Bg != null || node.BgPressed != null || node.Outline != null
                || node.OutlinePressed != null || node.TextColor != null || node.TextColorPressed != null;
            SetTextStops(node, idle, active, warnings, count: false);

            var fill = counter?["fill"] as JObject;
            idle = ReadPaint(fill, null, "idle", counter, null, "fillIdleGradient", true, warnings);
            active = ReadPaint(fill, null, "active", counter, null, "fillActiveGradient", true, warnings);
            // Counter fill gradients have independent state slots; only legacy solid-only fills
            // used the idle colour as the fallback. Never copy an idle gradient into a missing active slot.
            if (!active.HasValue) active.Solid = idle.Solid;
            // CountDisplay promotes counter typography when requested, but always publishes its
            // ink and gradient as fallback variables. Even an inline-priority key can theme them.
            TextCss(ref idle, css.CounterIdle, false, true, warnings);
            TextCss(ref active, css.CounterActive, false, true, warnings);
            node.CountTextColor = idle.Solid;
            node.CountTextColorPressed = active.Solid;
            node.UseCustomCountTextColor |= idle.HasValue || active.HasValue;
            if (node.UseCustomCountTextColor) node.CountTextOpacity = 1f;
            SetTextStops(node, idle, active, warnings, count: true);
        }

        private static float[] TransparentDmNoteColor(float[] source)
            => source == null ? new[] { 1f, 1f, 1f, 0f } : new[] { source[0], source[1], source[2], 0f };

        private static void CssImage(ref DmNotePaint paint, string image, string field, DmNoteWarnings warnings)
        {
            if (string.IsNullOrWhiteSpace(image)) return;
            var gradient = DmNoteGradient.FromCss(field, image);
            if (gradient != null) paint.Gradient = gradient;
            else if (image.Equals("none", StringComparison.OrdinalIgnoreCase) || DmNoteCss.ParseColor(image) != null)
                paint.Gradient = null;
            else if (image.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase))
                warnings?.Add(field + ": " + I18n.Tr("dmnote_gradient_invalid"));
        }

        private static void BackgroundCss(ref DmNotePaint paint, DmNoteCssScope scope, bool inline, DmNoteWarnings warnings)
        {
            string color = scope.Property("background-color", "--key-bg", inline, "background");
            paint.Solid = DmNoteCss.ParseColor(color) ?? paint.Solid;
            string image = scope.Property("background-image", null, inline && paint.Gradient != null, "background");
            if (!inline && image == null) image = scope.Get("--key-bg-image") ?? scope.Get("--key-bg");
            CssImage(ref paint, image, "background-image", warnings);
        }

        private static float BorderCss(ref DmNotePaint paint, DmNoteCssScope scope, bool inline, float width, DmNoteWarnings warnings)
        {
            string color = scope.Property("border-color", "--key-border", inline, "border");
            paint.Solid = DmNoteCss.ParseColor(color) ?? DmNoteCssMapping.ParseBorder(color, out _) ?? paint.Solid;
            string thickness = scope.Property("border-width", "--key-border", inline, "border");
            DmNoteCssMapping.ParseBorder(thickness, out float parsed);
            if (IsFinite(parsed)) width = parsed;
            if (!inline)
            {
                // A plain border styles the root; the public --key-border property also resets
                // DM Note's child gradient ring and its spacing.
                string image = scope.Get("--key-border-image");
                if (image != null) CssImage(ref paint, image, "--key-border-image", warnings);
                else if (scope.Get("--key-border") != null) paint.Gradient = null;
            }
            if (width == 0f)
            {
                paint.Gradient = null;
                paint.Solid = TransparentDmNoteColor(paint.Solid);
            }
            return width;
        }

        private static void TextCss(ref DmNotePaint paint, DmNoteCssScope scope, bool inline, bool count, DmNoteWarnings warnings)
        {
            bool hadGradient = paint.Gradient != null;
            string image, glyphColor;
            if (count)
            {
                string color = scope.Property("color", "--counter-color", false);
                paint.Solid = DmNoteCss.ParseColor(color) ?? paint.Solid;
                string variable = scope.Get("--counter-color");
                image = scope.Property("background-image", "--counter-fill-image", false, "background") ?? variable;
                // The variable resets a saved fill, but cannot replace the winning ordinary
                // ink a second time. An explicit glyph fill still paints over that ink.
                glyphColor = scope.Property("-webkit-text-fill-color", "--counter-text-fill-color", false)
                    ?? (variable == null ? null : color);
            }
            else
            {
                // A plain root colour is inherited by a solid label. The actual gradient is
                // on the child [data-key-label]; only its paint declarations can replace it.
                paint.Solid = DmNoteCss.ParseColor(scope.Property("color", null, inline)) ?? paint.Solid;
                bool inlineGlyph = inline && hadGradient;
                string variable = inlineGlyph ? null : scope.Get("label:--key-text-color") ?? scope.Get("--key-text-color");
                glyphColor = scope.Property("label:color", null, inlineGlyph) ?? variable;
                image = scope.Property("label:background-image", null, inlineGlyph, "label:background");
                if (!inlineGlyph && image == null)
                    image = scope.Get("label:--key-text-image") ?? scope.Get("--key-text-image") ?? variable;
            }
            float[] ink = DmNoteCss.ParseColor(glyphColor);
            if (ink != null) paint.Solid = ink;
            // Transparent ink exposes the background image, opaque ink covers it. In counter
            // markup an explicit -webkit-text-fill-color:currentcolor restores ordinary ink.
            if (image != null && (hadGradient || (ink ?? paint.Solid)?[3] == 0f))
                CssImage(ref paint, image, count ? "--counter-fill-image" : "--key-text-image", warnings);
            if (ink != null && ink[3] != 0f
                || string.Equals(glyphColor, "currentcolor", StringComparison.OrdinalIgnoreCase) && paint.Solid?[3] != 0f)
                paint.Gradient = null;
        }

        private static (float[] Start, float[] End) GradientEnds(DmNotePaint paint, bool horizontal)
        {
            if (paint.Gradient == null) return (paint.Solid, paint.Solid);
            Color first, last;
            if (horizontal) paint.Gradient.Horizontal(out first, out last);
            else paint.Gradient.Vertical(out first, out last);
            return (DmColorArray(first), DmColorArray(last));
        }

        private static void SetShapeStops(FmNode node, DmNotePaint idle, DmNotePaint active, bool outline)
        {
            if (idle.Gradient == null && active.Gradient == null) return;
            bool separate = idle.Gradient == null || !idle.Gradient.SamePaint(active.Gradient);
            var normal = GradientEnds(idle, false);
            var pressed = separate ? GradientEnds(active, false) : default;
            var normalPaint = idle.Gradient?.ShapePaint;
            var pressedPaint = separate ? active.Gradient?.ShapePaint : null;
            normalPaint?.BindEditableEndpoints(normal.Start, normal.End);
            pressedPaint?.BindEditableEndpoints(pressed.Start, pressed.End);
            if (outline)
            {
                node.UseOutlineGradient = true;
                node.OutlineGradientPaint = normalPaint;
                node.OutlineGradientPaintPressed = pressedPaint;
                node.UsePressedOutlineGradient = separate;
                (node.OutlineGradientTop, node.OutlineGradientBottom) = normal;
                if (separate) (node.OutlineGradientTopPressed, node.OutlineGradientBottomPressed) = pressed;
            }
            else
            {
                node.UseBackgroundGradient = true;
                node.BackgroundGradientPaint = normalPaint;
                node.BackgroundGradientPaintPressed = pressedPaint;
                node.UsePressedBackgroundGradient = separate;
                (node.BackgroundGradientTop, node.BackgroundGradientBottom) = normal;
                if (separate) (node.BackgroundGradientTopPressed, node.BackgroundGradientBottomPressed) = pressed;
            }
        }

        private static void SetTextStops(FmNode node, DmNotePaint idle, DmNotePaint active, DmNoteWarnings warnings, bool count)
        {
            if (idle.Gradient == null && active.Gradient == null) return;
            bool separate = idle.Gradient == null || !idle.Gradient.SamePaint(active.Gradient);
            var normal = GradientEnds(idle, true);
            var pressed = separate ? GradientEnds(active, true) : default;
            var normalPaint = idle.Gradient?.TextPaint;
            var pressedPaint = separate ? active.Gradient?.TextPaint : null;
            normalPaint?.BindEditableEndpoints(normal.Start, normal.End);
            pressedPaint?.BindEditableEndpoints(pressed.Start, pressed.End);
            void ReportGlyphLimit(DmNoteGradient gradient)
            {
                var p = gradient?.TextPaint;
                if (p != null && (p.BandCuts.Length > 2 || p.Positions[0] != 0f || p.Positions[1] != 1f))
                    warnings?.Add(gradient.Field + ": " + I18n.Tr("dmnote_gradient_glyph"));
            }
            ReportGlyphLimit(idle.Gradient);
            if (!ReferenceEquals(idle.Gradient, active.Gradient)) ReportGlyphLimit(active.Gradient);
            if (count)
            {
                node.UseCountTextGradient = true;
                node.CountTextGradientPaint = normalPaint;
                node.CountTextGradientPaintPressed = pressedPaint;
                node.UsePressedCountTextGradient = separate;
                (node.CountTextGradientLeft, node.CountTextGradientRight) = normal;
                if (separate) (node.CountTextGradientLeftPressed, node.CountTextGradientRightPressed) = pressed;
            }
            else
            {
                node.UseTextGradient = true;
                node.TextGradientPaint = normalPaint;
                node.TextGradientPaintPressed = pressedPaint;
                node.UsePressedTextGradient = separate;
                (node.TextGradientLeft, node.TextGradientRight) = normal;
                if (separate) (node.TextGradientLeftPressed, node.TextGradientRightPressed) = pressed;
            }
        }

        private static void ApplyDmNoteFontStyles(FmNode node, JObject raw, JObject position, JObject counter,
            DmNoteCssMapping css, bool inline)
        {
            // DM Note's label defaults to bold whereas the counter defaults to weight 500.
            // Do not leak a label's bold/italic settings into an otherwise untouched counter.
            node.FontStyleFlags = ResolveDmNoteFontFlags(raw, position, css.Idle, inline, false, 1, out bool labelStyle);
            node.CountFontStyleFlags = ResolveDmNoteFontFlags(counter, null, css.CounterIdle, inline, true, 0, out bool counterStyle);
            node.UseCustomCountFontStyle = counterStyle || labelStyle && node.FontStyleFlags != node.CountFontStyleFlags;
            node.UseCustomTextStyle = labelStyle || counterStyle;
        }

        private static int ResolveDmNoteFontFlags(JObject raw, JObject position, DmNoteCssScope css, bool inline,
            bool count, int fallback, out bool hasStyle)
        {
            float weight = ReadNumber(raw, position, "fontWeight", float.NaN);
            bool hasWeight = IsFinite(weight);
            bool hasBold = HasAnyToken(raw, position, "fontBold");
            bool bold = (fallback & 1) != 0;
            if (hasWeight || hasBold || inline)
            {
                if (!hasWeight) weight = count ? 500f : 400f;
                bool addBold = ReadBool(raw, position, "fontBold", !count && !hasWeight);
                bold = weight + (addBold ? 300f : 0f) >= DmNoteCssMapping.BoldWeight;
            }
            int cssWeight = DmNoteCssMapping.ParseWeight(css.Property("font-weight", null, inline));
            if (cssWeight >= 0) bold = cssWeight >= DmNoteCssMapping.BoldWeight;
            bool italic = ReadBool(raw, position, "fontItalic", (fallback & 2) != 0);
            bool underline = ReadBool(raw, position, "fontUnderline", (fallback & 4) != 0);
            bool strike = ReadBool(raw, position, "fontStrikethrough", (fallback & 64) != 0);
            string style = css.Property("font-style", null, inline);
            if (style == "italic" || style == "oblique" || style == "normal") italic = style != "normal";
            string decoration = css.Property("text-decoration", null, inline);
            if (!string.IsNullOrWhiteSpace(decoration))
            {
                underline = decoration.IndexOf("underline", StringComparison.OrdinalIgnoreCase) >= 0;
                strike = decoration.IndexOf("line-through", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            hasStyle = inline || hasWeight || hasBold || cssWeight >= 0 || style != null || decoration != null
                || HasAnyToken(raw, position, "fontItalic", "fontUnderline", "fontStrikethrough",
                    "fontLowercase", "fontUppercase", "fontSmallCaps");
            int flags = (bold ? 1 : 0) | (italic ? 2 : 0) | (underline ? 4 : 0) | (strike ? 64 : 0);
            if (ReadBool(raw, position, "fontLowercase", (fallback & 8) != 0)) flags |= 8;
            if (ReadBool(raw, position, "fontUppercase", (fallback & 16) != 0)) flags |= 16;
            if (ReadBool(raw, position, "fontSmallCaps", (fallback & 32) != 0)) flags |= 32;
            return flags;
        }

        private static void ApplyDmNoteRain(FmNode node, JObject raw, JObject position, DmNoteWarnings warnings)
        {
            float width = ReadNumber(raw, position, "noteWidth", "rainWidth", node.Width);
            node.RainWidth = Mathf.Clamp(width, 1f, 2000f);
            // "noteHeight"/"noteSpeed" are tried FIRST because every other note-scoped field in
            // this file uses the note* prefix (noteColor/noteOpacity/noteOffsetX,Y/noteBorder*/
            // noteAlignment/noteEnabled/noteGradient/noteRadius), and only these two had a bare
            // "rain" prefix. Read both spellings in note-first order: whichever DmNote actually
            // writes wins, and a preset using the other one still imports instead of silently
            // falling back to the global per-row value.
            // 先试 "noteHeight"/"noteSpeed"，因为本文件里其它所有 note 作用域字段都用 note* 前缀
            // （noteColor/noteOpacity/noteOffsetX,Y/noteBorder*/noteAlignment/noteEnabled/
            // noteGradient/noteRadius），只有这两个用了裸 "rain" 前缀。按 note 优先的顺序两种
            // 拼写都读：DmNote 实际写的那个胜出，用另一个的预设也能导入，而不是静默退回按排全局值。
            float height = ReadNumber(raw, position, "noteHeight", "rainHeight", 0f);
            if (height > 0f) node.RainHeight = height;
            float speed = ReadNumber(raw, position, "noteSpeed", "rainSpeed", 0f);
            if (speed > 0f) node.RainSpeed = speed;
            Color top = Color.white;
            Color bottom = Color.white;
            if (TryReadColor(raw, position, "noteColor", out Color rain))
            {
                top = rain;
                bottom = rain;
                node.UseCustomRainColor = true;
            }
            var rainGradient = TryReadGradientStops(ReadDmNoteToken(raw, position, "noteGradient") as JObject,
                "noteGradient", false, warnings) ?? TryReadGradientStops(ReadDmNoteToken(raw, position, "noteColor") as JObject,
                "noteColor", false, warnings);
            if (rainGradient != null)
            {
                rainGradient.Vertical(out top, out bottom);
                node.UseCustomRainColor = true;
            }
            if (node.UseCustomRainColor || HasAnyToken(raw, position, "noteOpacity", "noteOpacityTop", "noteOpacityBottom"))
            {
                node.UseCustomRainColor = true;
                // Modern stops carry per-stop alpha; the DmNote renderer multiplies the whole
                // paint by noteOpacity. Only its older direct-color path reads the two end opacities.
                bool modern = rainGradient?.Paint != null;
                float opacity = ReadNumber(raw, position, "noteOpacity", modern ? 100f : 80f);
                top.a *= Mathf.Clamp01((modern ? opacity : ReadNumber(raw, position, "noteOpacityTop", opacity)) / 100f);
                bottom.a *= Mathf.Clamp01((modern ? opacity : ReadNumber(raw, position, "noteOpacityBottom", opacity)) / 100f);
                node.RainColorTop = DmColorArray(top);
                node.RainColorBottom = DmColorArray(bottom);
                node.RainGradientPaint = rainGradient?.RainPaint;
                if (node.RainGradientPaint != null)
                {
                    node.RainGradientPaint.Opacity = Mathf.Clamp01(opacity / 100f);
                    node.RainGradientPaint.BindEditableEndpoints(node.RainColorTop, node.RainColorBottom);
                }
            }
            node.UseCustomRainGlow = true;
            node.RainGlowEnabled = ReadBool(raw, position, "noteGlowEnabled", false);
            if (node.RainGlowEnabled)
            {
                node.RainGlowRange = Mathf.Clamp(ReadNumber(raw, position, "noteGlowSize", 10f), 0f, 50f);
                float alpha = ReadNumber(raw, position, "noteGlowOpacity", 70f);
                float lo = Mathf.Clamp01(ReadNumber(raw, position, "noteGlowOpacityBottom", alpha) / 100f);
                float hi = Mathf.Clamp01(ReadNumber(raw, position, "noteGlowOpacityTop", alpha) / 100f);
                JToken glowToken = ReadDmNoteToken(raw, position, "noteGlowColor");
                var gradient = TryReadGradientStops(ReadDmNoteToken(raw, position, "noteGlowGradient") as JObject,
                    "noteGlowGradient", false, warnings) ?? TryReadGradientStops(glowToken as JObject, "noteGlowColor", false, warnings);
                Color low = Color.white, high = Color.white;
                if (gradient == null && glowToken == null && rainGradient != null)
                    gradient = rainGradient.ColorOnly("noteGlowColor");
                if (gradient != null)
                {
                    gradient.Vertical(out high, out low);
                    if (gradient.RainPaint != null) warnings.Add(I18n.Tr("dmnote_flat_glow"));
                }
                else high = low = ReadColor(raw, position, glowToken == null ? "noteColor" : "noteGlowColor", Color.white);
                node.RainGlowOpacity = Mathf.Max(lo, hi);
                if (node.RainGlowOpacity > 0f)
                {
                    high.a *= hi / node.RainGlowOpacity;
                    low.a *= lo / node.RainGlowOpacity;
                }
                node.RainGlowFollowBody = false;
                node.RainGlowColor = DmColorArray(low);
                if (!high.Equals(low)) node.RainGlowColorTop = DmColorArray(high);
            }
            if (raw["quartzNoteShadow"] != null || position["quartzNoteShadow"] != null)
            {
                node.UseCustomRainShadow = true;
                node.RainShadowEnabled = ReadBool(raw, position, "quartzNoteShadow", false);
                node.RainShadowColor = DmColorArray(ReadColor(raw, position, "quartzNoteShadowColor", new Color(0f, 0f, 0f, 0.5f)));
                node.RainShadowOffsetX = Mathf.Clamp(ReadNumber(raw, position, "quartzNoteShadowX", 3f), -64f, 64f);
                node.RainShadowOffsetY = Mathf.Clamp(ReadNumber(raw, position, "quartzNoteShadowY", -3f), -64f, 64f);
            }
            float borderWidth = ReadNumber(raw, position, "noteBorderWidth", float.NaN);
            if (IsFinite(borderWidth) || HasAnyToken(raw, position, "noteBorderColor"))
            {
                borderWidth = IsFinite(borderWidth) ? Mathf.Clamp(borderWidth, 0f, 20f) : 0f;
                node.UseCustomRainOutline = true;
                node.RainOutlineEnabled = borderWidth > 0f;
                node.RainOutlineWidth = borderWidth;
                Color border = ReadColor(raw, position, "noteBorderColor", Color.white);
                float borderOpacity = Mathf.Clamp01(ReadNumber(raw, position, "noteBorderOpacity", 100f) / 100f);
                if (float.IsNaN(borderOpacity)) borderOpacity = 1f;
                border.a *= borderOpacity;
                node.RainOutlineColor = DmColorArray(border);
            }
            if (raw["noteBorderSide"] != null || position["noteBorderSide"] != null)
            {
                node.UseCustomRainBorderSides = true;
                node.RainBorderSides = ResolveDmNoteSide(ReadString(raw, position, "noteBorderSide", "all"));
            }
            float radius = ReadNumber(raw, position, "noteBorderRadius", 0f);
            if (radius <= 0f) radius = ReadNumber(raw, position, "noteRadius", 0f);
            if (raw["noteBorderRadius"] != null || raw["noteRadius"] != null
                || position["noteBorderRadius"] != null || position["noteRadius"] != null)
            {
                node.UseCustomRainCornerRadius = true;
                node.RainCornerRadius = Mathf.Clamp(radius, 0f, 20f);
            }
            if (raw["ghostNoteColor"] != null || position["ghostNoteColor"] != null)
                warnings.Add(I18n.Tr("dmnote_skip_ghost"));
        }

        /// <summary>Keep both position arrays, bindings and per-tab settings on the same page.
        /// Only a missing selection can fall back to another page.</summary>
        private static (string Name, JArray Keys, JArray Stats) SelectDmNoteTab(JObject root, JToken keys, JToken stats)
        {
            (string Name, JArray Keys, JArray Stats) ReadTab(string tab)
            {
                var keyRows = SelectDmNoteTabArray(keys, tab);
                var statRows = SelectDmNoteTabArray(stats, tab);
                // Count all raw rows, including those that cannot produce a node, before
                // probing a fallback page or constructing any nodes for the selected page.
                if ((long)(keyRows?.Count ?? 0) + (statRows?.Count ?? 0) > MaxDmNoteElements)
                    throw new FormatException("too many elements (max " + MaxDmNoteElements + ")");
                return (tab, keyRows, statRows);
            }

            string selected = root["selectedKeyType"]?.ToString();
            if (!string.IsNullOrWhiteSpace(selected)
                && (TabExists(keys, selected) || TabExists(stats, selected)))
                return ReadTab(selected); // An explicitly empty page is still the user's selection.

            var inspected = new HashSet<JArray>();
            bool HasNode(JArray rows, bool stat)
            {
                // In the legacy flat form the same array can accompany several named pages.
                if (rows == null || rows.Count == 0 || !inspected.Add(rows)) return false;
                foreach (var raw in rows.OfType<JObject>())
                {
                    int type = stat ? ResolveDmNoteStatType(raw, null) : 0;
                    if ((!stat || type != 0) && TryReadDmNoteBounds(raw, raw["position"] as JObject, type, out _))
                        return true;
                }
                return false;
            }

            var keyTabs = (keys as JObject)?.Properties() ?? Enumerable.Empty<JProperty>();
            var statTabs = (stats as JObject)?.Properties() ?? Enumerable.Empty<JProperty>();
            string firstWithRows = null;
            foreach (var tab in keyTabs.Concat(statTabs))
            {
                var candidate = ReadTab(tab.Name);
                if (HasNode(candidate.Keys, false) || HasNode(candidate.Stats, true)) return candidate;
                if (candidate.Keys?.Count > 0 || candidate.Stats?.Count > 0) firstWithRows ??= tab.Name;
            }
            // With no usable page, preserve the distinction between unsupported rows and no rows.
            return ReadTab(firstWithRows ?? "default");
        }

        private static bool TabExists(JToken table, string tab)
        {
            if (string.IsNullOrEmpty(tab)) return false;
            return table is JObject obj && obj[tab] is JArray;
        }

        /// <summary>Strict lookup: a missing tab yields null instead of silently borrowing another
        /// tab's elements (the caller treats null as "this table has nothing for the chosen tab").
        /// 严格按 tab 取数组；缺失时返回 null，绝不借用别的 tab 造成元素与键名错位。</summary>
        private static JArray SelectDmNoteTabArray(JToken table, string tab)
        {
            if (table is JArray direct) return direct;
            if (table is JObject obj && !string.IsNullOrEmpty(tab))
                return obj[tab] as JArray;
            return null;
        }

        private static int ResolveDmNoteStatType(JObject raw, DmNoteWarnings warnings)
        {
            JObject position = raw["position"] as JObject ?? raw;
            string type = ReadString(raw, position, "statType", ReadString(raw, position, "type", "")).ToLowerInvariant();
            if (type.Contains("total")) return 2;
            if (type.Contains("kps") && !type.Contains("avg") && !type.Contains("max")) return 1;
            warnings?.Add(string.IsNullOrEmpty(type)
                ? I18n.Tr("dmnote_skip_stat_untyped")
                : I18n.Tr("dmnote_skip_stat"));
            return 0;
        }

        private static int ResolveDmNoteAlign(string value)
        {
            if (string.Equals(value, "left", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(value, "right", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        private static string ApplyDmNoteKeySlot(FmNode node, JToken slot)
        {
            if (slot == null || slot.Type == JTokenType.Null) return "";
            if (slot.Type == JTokenType.String || slot.Type == JTokenType.Integer)
            {
                string label = slot.ToString();
                node.KeyBind = ResolveDmNoteKeyName(label);
                return label;
            }
            if (slot is JObject multi && multi["keys"] is JArray members && members.Count >= 2
                && members.Count <= FmKeyBinding.MaxMembers && multi["match"]?.Type == JTokenType.String)
            {
                string mode = (string)multi["match"];
                if (mode == "all" || mode == "any")
                {
                    var names = new string[members.Count];
                    for (int i = 0; i < members.Count; i++)
                    {
                        string member = members[i].Type == JTokenType.String ? (string)members[i] : "";
                        if (member.IndexOf('+') < 0 && member.IndexOf('|') < 0)
                            names[i] = ResolveDmNoteKeyName(member);
                    }
                    node.KeyBind = string.Join(mode == "any" ? "|" : "+", names);
                    if (node.Binding.IsBound) return node.Binding.DisplayName;
                    node.KeyBind = "";
                }
            }
            // Never drop just the unknown member of a chord: doing so changes which presses count.
            return "";
        }

        private static int ReadDmNoteCount(JObject raw, JObject position)
        {
            if (!(ReadDmNoteToken(raw, position, "count") is JValue token)) return 0;
            string text = Convert.ToString(token.Value, CultureInfo.InvariantCulture);
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
                return (int)Math.Max(0L, Math.Min(int.MaxValue, integer));
            if (token.Type == JTokenType.Integer) return text.StartsWith("-", StringComparison.Ordinal) ? 0 : int.MaxValue;
            // Accept older fractional/numeric-string counts with the same midpoint rule, without
            // passing through single precision. A double represents every destination int exactly.
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value) || double.IsInfinity(value)) return 0;
            return (int)Math.Round(Math.Min(int.MaxValue, Math.Max(0d, value)), MidpointRounding.ToEven);
        }

        private static string ResolveDmNoteKeyName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string label = value.Trim();
            if (label == "=") return KeyCode.Equals.ToString();
            if (label == "*") return KeyCode.KeypadMultiply.ToString();
            // DmNote names the main number row with single digits and uses multi-digit VK labels too.
            if (label.Length == 1 && label[0] >= '0' && label[0] <= '9')
                return ((KeyCode)((int)KeyCode.Alpha0 + label[0] - '0')).ToString();
            if (int.TryParse(label, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numeric))
            {
                KeyCode numericKey = ResolveDmNumericKey(numeric);
                if (numericKey != KeyCode.None) return numericKey.ToString();
                if (numeric >= 0 && numeric <= 9)
                    return ((KeyCode)((int)KeyCode.Alpha0 + numeric)).ToString();
                return "";
            }
            string normalized = new string(label.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            if (normalized.StartsWith("KEY", StringComparison.Ordinal) && normalized.Length > 3)
                normalized = normalized.Substring(3);
            if (normalized.StartsWith("DIGIT", StringComparison.Ordinal) && normalized.Length > 5)
                normalized = normalized.Substring(5);
            if (normalized.StartsWith("NUMPAD", StringComparison.Ordinal) && normalized.Length > 6)
            {
                string pad = normalized.Substring(6);
                if (pad.Length == 1 && pad[0] >= '0' && pad[0] <= '9')
                    return ((KeyCode)((int)KeyCode.Keypad0 + (pad[0] - '0'))).ToString();
                switch (pad)
                {
                    // Unity has a distinct KeypadEnter and KeypadDelete. DM Note's own labels are
                    // "NUMPAD RETURN" and "NUMPAD DELETE" (numpad_override_label, by scan code), so
                    // both previously fell into the next-best branch: the numpad ENTER triggered the
                    // MAIN Return, and NUMPAD DELETE was resolved to KeypadPeriod. On a layout that
                    // uses the numeric keypad for a whole piano column, both are unplayable keys —
                    // and unlike a plain digit there is no main-row equivalent the player would
                    // stumble onto by accident.
                    // Unity 有独立的 KeypadEnter 与 KeypadDelete。DM Note 自身的标签是
                    // 「NUMPAD RETURN」与「NUMPAD DELETE」（numpad_override_label 按扫描码给出），
                    // 此前两者都被降级到次优分支：小键盘回车触发**主**回车，NUMPAD DELETE 被解析成
                    // KeypadPeriod。在用整个小键盘排做一列琴键的布局上，这两个键完全没法按——而且与
                    // 普通数字不同，玩家不会「误触」到主键行的对应键而察觉。
                    case "ENTER": return KeyCode.KeypadEnter.ToString();
                    case "RETURN": return KeyCode.KeypadEnter.ToString();
                    // Unity's KeyCode has NO keypad delete: the numeric block's non-Enter key is
                    // KeypadPeriod, so that is the closest faithful target. What the previous
                    // revision got wrong here was NUMPAD ENTER, which triggered the MAIN Return.
                    // Unity 的 KeyCode **没有**小键盘 Delete：数字区除回车外的那个键是 KeypadPeriod，
                    // 故取它作为最贴近的映射。此前真正出错的是 NUMPAD ENTER——它触发的是**主**回车。
                    case "DELETE": case "DEL": return KeyCode.KeypadPeriod.ToString();
                    case "DECIMAL": case "PERIOD": case "DOT": return KeyCode.KeypadPeriod.ToString();
                    case "PLUS": case "ADD": return KeyCode.KeypadPlus.ToString();
                    case "MINUS": case "SUBTRACT": return KeyCode.KeypadMinus.ToString();
                    case "MULTIPLY": case "STAR": case "ASTERISK": return KeyCode.KeypadMultiply.ToString();
                    case "DIVIDE": case "SLASH": return KeyCode.KeypadDivide.ToString();
                    case "EQUALS": case "EQUAL": return KeyCode.KeypadEquals.ToString();
                }
            }
            // A bare digit that survived the prefix strips ("DIGIT5"/"key_5" → "5") must NOT reach
            // Enum.TryParse: numeric strings parse as enum VALUES there, so "5" became (KeyCode)5
            // — an undefined code that never fires — while a genuinely bare "5" took the numeric
            // branch above and correctly became Alpha5. One key, two label spellings, two
            // outcomes; the main-row digits of an imported preset came out silently unbound with
            // a "successfully imported" message. Route the digit through the same Alpha mapping
            // the numeric branch uses. / 经过前缀剥离后剩下的裸数字（"DIGIT5"/"key_5" → "5"）
            // 绝不能落到 Enum.TryParse：数值字符串在那里会被解析成枚举**值**，"5" 变成
            // (KeyCode)5——一个永不触发的未定义键码——而真正的裸 "5" 走上方数字分支正确得到
            // Alpha5。同一个键、两种标签拼写、两种结局；导入预设的主键盘数字键就这样静默失绑，
            // 界面却报告「导入成功」。把数字送进与数字分支相同的 Alpha 映射。
            if (normalized.Length == 1 && normalized[0] >= '0' && normalized[0] <= '9')
                return ((KeyCode)((int)KeyCode.Alpha0 + (normalized[0] - '0'))).ToString();
            if (Enum.TryParse(normalized, true, out KeyCode direct) && direct != KeyCode.None)
                return direct.ToString();
            switch (normalized)
            {
                case "ESC": return KeyCode.Escape.ToString();
                case "RETURN": case "ENTER": return KeyCode.Return.ToString();
                case "SPACE": return KeyCode.Space.ToString();
                case "BACK": return KeyCode.Backspace.ToString();
                case "DEL": return KeyCode.Delete.ToString();
                case "INS": return KeyCode.Insert.ToString();
                case "PGUP": return KeyCode.PageUp.ToString();
                case "PGDN": return KeyCode.PageDown.ToString();
                case "LEFT": return KeyCode.LeftArrow.ToString();
                case "RIGHT": return KeyCode.RightArrow.ToString();
                case "UP": return KeyCode.UpArrow.ToString();
                case "DOWN": return KeyCode.DownArrow.ToString();
                case "DOT": case "PERIOD": return KeyCode.Period.ToString();
                case "FORWARDSLASH": case "SLASH": return KeyCode.Slash.ToString();
                case "LCONTROL": case "LEFTCONTROL": case "LEFTCTRL": case "CTRL": case "CONTROL": case "LCTRL":
                    return KeyCode.LeftControl.ToString();
                case "RCONTROL": case "RIGHTCONTROL": case "RIGHTCTRL": case "RCTRL": case "HANJA":
                    return KeyCode.RightControl.ToString();
                case "LALT": case "LEFTALT": return KeyCode.LeftAlt.ToString();
                case "RALT": case "RIGHTALT": case "ALTGR": case "HANGUL": return KeyCode.RightAlt.ToString();
                case "PRINTSCREEN": case "PRTSC": case "PRTSCR": case "SYSREQ": return KeyCode.Print.ToString();
                case "CONTEXTMENU": return KeyCode.Menu.ToString();
                case "CAPSLOCK": return KeyCode.CapsLock.ToString();
                case "COMMA": return KeyCode.Comma.ToString();
                case "PLUS": return KeyCode.Plus.ToString();
                case "MINUS": return KeyCode.Minus.ToString();
                case "EQUAL": case "EQUALS": return KeyCode.Equals.ToString();
                case "SEMICOLON": return KeyCode.Semicolon.ToString();
                case "QUOTE": return KeyCode.Quote.ToString();
                case "BACKQUOTE": case "GRAVE": case "SECTION": return KeyCode.BackQuote.ToString();
                case "SQUAREBRACKETOPEN": case "OPENBRACKET": case "LBRACKET": return KeyCode.LeftBracket.ToString();
                case "SQUAREBRACKETCLOSE": case "CLOSEBRACKET": case "RBRACKET": return KeyCode.RightBracket.ToString();
                case "BACKSLASH": return KeyCode.Backslash.ToString();
                default: return "";
            }
        }

        /// <summary>Common Windows virtual-key numbers, used for DmNote's numeric labels. /
        /// 常见 Windows 虚拟键码，用于 DmNote 的数字标签。
        ///
        /// DmNote's own source decides what these mean (src-tauri/src/keyboard/labels.rs): "21" is
        /// Right Alt / the Hangul 한영 key (VK 0xA5 or 0x15), and a numeric label that matches no
        /// named key falls back to the raw vk_code in decimal. A previous revision of this file
        /// "corrected" those ids into keypad row/column guesses; the source shows that was wrong and
        /// the virtual-key reading is the right one. Bare "1"/"2" are the MAIN row digits — the
        /// numeric keypad labels are "NUMPAD 1" / "NUMPAD 2" and take the branch above.
        /// DmNote 源码 (labels.rs) 决定了这些数字的含义："21" 是右 Alt／韩文한영键（VK 0xA5 或
        /// 0x15）；无对应具名键的数字标签回退成十进制 vk_code。本文件此前某个版本把这些 id「修正」
        /// 成小键盘排/列的猜测——源码证明那是错的，虚拟键读法才是对的。裸的 "1"/"2" 是**主**键盘
        /// 数字行；小键盘的标签是「NUMPAD 1」/「NUMPAD 2」，走上面那个分支。
        /// </summary>
        private static KeyCode ResolveDmNumericKey(int value)
        {
            if (value >= 0x30 && value <= 0x39) return (KeyCode)((int)KeyCode.Alpha0 + value - 0x30);
            if (value >= 0x41 && value <= 0x5A) return (KeyCode)((int)KeyCode.A + value - 0x41);
            if (value >= 0x60 && value <= 0x69) return (KeyCode)((int)KeyCode.Keypad0 + value - 0x60);
            if (value >= 0x70 && value <= 0x7E) return (KeyCode)((int)KeyCode.F1 + value - 0x70);
            switch (value)
            {
                case 0x08: return KeyCode.Backspace;
                case 0x09: return KeyCode.Tab;
                case 0x0D: return KeyCode.Return;
                case 0x10: return KeyCode.LeftShift;
                case 0x11: return KeyCode.LeftControl;
                case 0x12: return KeyCode.LeftAlt;
                case 0x13: return KeyCode.Pause;
                case 0x15: case 0xA5: return KeyCode.RightAlt;
                case 0x19: case 0xA3: return KeyCode.RightControl;
                case 0x14: return KeyCode.CapsLock;
                case 0x1B: return KeyCode.Escape;
                case 0x20: return KeyCode.Space;
                case 0x21: return KeyCode.PageUp;
                case 0x22: return KeyCode.PageDown;
                case 0x23: return KeyCode.End;
                case 0x24: return KeyCode.Home;
                case 0x25: return KeyCode.LeftArrow;
                case 0x26: return KeyCode.UpArrow;
                case 0x27: return KeyCode.RightArrow;
                case 0x28: return KeyCode.DownArrow;
                case 0x2C: return KeyCode.Print;
                case 0x2D: return KeyCode.Insert;
                case 0x2E: return KeyCode.Delete;
                case 0x5B: return KeyCode.LeftWindows;
                case 0x5C: return KeyCode.RightWindows;
                case 0x5D: return KeyCode.Menu;
                case 0x6A: return KeyCode.KeypadMultiply;
                case 0x6B: return KeyCode.KeypadPlus;
                case 0x6D: return KeyCode.KeypadMinus;
                case 0x6E: return KeyCode.KeypadPeriod;
                case 0x6F: return KeyCode.KeypadDivide;
                case 0x90: return KeyCode.Numlock;
                case 0x91: return KeyCode.ScrollLock;
                case 0xA0: return KeyCode.LeftShift;
                case 0xA1: return KeyCode.RightShift;
                case 0xA2: return KeyCode.LeftControl;
                case 0xA4: return KeyCode.LeftAlt;
                case 0xBA: return KeyCode.Semicolon;
                case 0xBB: return KeyCode.Equals;
                case 0xBC: return KeyCode.Comma;
                case 0xBD: return KeyCode.Minus;
                case 0xBE: return KeyCode.Period;
                case 0xBF: return KeyCode.Slash;
                case 0xC0: return KeyCode.BackQuote;
                case 0xDB: return KeyCode.LeftBracket;
                case 0xDC: return KeyCode.Backslash;
                case 0xDD: return KeyCode.RightBracket;
                case 0xDE: return KeyCode.Quote;
                default: return KeyCode.None;
            }
        }

        private static float[] DmColorArray(Color c) => new[] { c.r, c.g, c.b, c.a };

        private static DmNoteGradient TryReadGradientStops(JObject gradient, string field, bool legacyHorizontal,
            DmNoteWarnings warnings)
        {
            if (gradient == null) return null;
            if (!(gradient["stops"] is JArray stops))
            {
                bool hasTop = TryReadColor(gradient, "top", out Color top);
                bool hasBottom = TryReadColor(gradient, "bottom", out Color bottom);
                if (!hasTop && !hasBottom) return null;
                // Old text profiles used top/bottom as their left/right stops.
                return new DmNoteGradient(field, legacyHorizontal ? 90f : 180f, top,
                    hasBottom ? bottom : top);
            }

            // DM Note clamps positions and stably sorts before keeping its first eight stops.
            var sorted = new List<(float Position, Color Color)>(8);
            foreach (JToken token in stops)
            {
                var stop = token as JObject;
                float pos = ReadNumber(stop, null, "pos", float.NaN);
                if (!IsFinite(pos) || !TryReadColor(stop, "color", out Color color))
                {
                    sorted.Clear();
                    break;
                }
                pos = Mathf.Clamp01(pos);
                int at = 0;
                while (at < sorted.Count && sorted[at].Position <= pos) at++;
                if (at == 8) continue;
                if (sorted.Count == 8) sorted.RemoveAt(7);
                sorted.Insert(at, (pos, color));
            }
            if (sorted.Count < 2 || HasUnreadableNumber(gradient, null, "angle"))
            {
                warnings?.Add(field + ": " + I18n.Tr("dmnote_gradient_invalid"));
                return null;
            }
            return DmNoteGradient.FromStops(field, ReadNumber(gradient, null, "angle", 90f), sorted);
        }

        private static Color ReadColor(JObject outer, JObject inner, string name, Color fallback)
            => TryReadColor(outer, inner, name, out Color color) ? color : fallback;

        private static bool TryReadColor(JObject p, string name, out Color color)
            => TryReadColor(p, null, name, out color);

        private static bool TryReadColor(JObject outer, JObject inner, string name, out Color color)
        {
            Color missing = new Color(float.NaN, 0f, 0f, 0f);
            color = ParseColorToken(outer?[name], missing);
            if (IsFinite(color.r)) return true;
            if (!ReferenceEquals(outer, inner)) color = ParseColorToken(inner?[name], missing);
            if (IsFinite(color.r)) return true;
            color = Color.white;
            return false;
        }

        private static Color ParseColorToken(JToken token, Color fallback)
        {
            if (token == null || token.Type == JTokenType.Null) return fallback;
            if (token is JObject obj)
            {
                return ParseColorToken(ReadDmNoteToken(obj, null, "color")
                    ?? ReadDmNoteToken(obj, null, "value") ?? obj["fill"], fallback);
            }
            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                float v = token.Value<float>();
                if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
                return new Color(Mathf.Clamp01(v), Mathf.Clamp01(v), Mathf.Clamp01(v), 1f);
            }
            float[] channels = DmNoteCss.ParseColor(token.ToString());
            if (channels == null || !IsFinite(channels[0]) || !IsFinite(channels[1])
                || !IsFinite(channels[2]) || !IsFinite(channels[3])) return fallback;
            return new Color(Mathf.Clamp01(channels[0]), Mathf.Clamp01(channels[1]),
                Mathf.Clamp01(channels[2]), Mathf.Clamp01(channels[3]));
        }

        /// <summary>Read the first present alias from outer/inner, else the last argument (default).
        /// The args are "alias, alias, ..., default" — EVERY alias must be probed, not just the even
        /// indexes: a step-of-two walk silently dropped `x`, `w`, `row` and `zIndex`, which are real
        /// DmNote field names. / 依次探测所有别名，最后一个参数才是默认值；早期实现按步长 2 遍历，
        /// 会静默丢掉 x / w / row / zIndex 这些 DmNote 原生字段名。</summary>
        private static float ReadNumber(JObject outer, JObject inner, params object[] namesAndDefault)
        {
            int last = namesAndDefault.Length - 1;
            for (int i = 0; i < last; i++)
            {
                string name = namesAndDefault[i] as string;
                if (string.IsNullOrEmpty(name)) continue;
                JToken token = ReadDmNoteToken(outer, inner, name);
                if (token == null || token.Type == JTokenType.Null) continue;
                try
                {
                    float value = token.Value<float>();
                    if (!float.IsNaN(value) && !float.IsInfinity(value)) return value;
                }
                catch { }
            }
            return last < 0 ? 0f : Convert.ToSingle(namesAndDefault[last], CultureInfo.InvariantCulture);
        }

        /// <summary>True when one of the named tokens EXISTS but cannot be read as a finite float.
        /// A malformed value must not silently fall back to a default. / 命名字段存在但无法读成有限
        /// 浮点数时返回 true：坏值不能悄悄回退成默认值。</summary>
        private static bool HasUnreadableNumber(JObject outer, JObject inner, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                JToken token = ReadDmNoteToken(outer, inner, names[i]);
                if (token == null || token.Type == JTokenType.Null) continue;
                float value;
                try { value = token.Value<float>(); }
                catch { return true; }
                if (float.IsNaN(value) || float.IsInfinity(value)) return true;
            }
            return false;
        }

        private static bool ReadBool(JObject p, string name, bool fallback)
            => ReadBool(p, null, name, fallback);

        private static bool ReadBool(JObject outer, JObject inner, string name, bool fallback)
        {
            JToken token = ReadDmNoteToken(outer, inner, name);
            if (token == null || token.Type == JTokenType.Null) return fallback;
            if (token.Type == JTokenType.Boolean) return token.Value<bool>();
            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float) return token.Value<float>() != 0f;
            return bool.TryParse(token.ToString(), out bool parsed) ? parsed : fallback;
        }

        private static bool HasAnyToken(JObject outer, JObject inner, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
                if (ReadDmNoteToken(outer, inner, names[i]) != null) return true;
            return false;
        }

        private static JToken ReadDmNoteToken(JObject outer, JObject inner, string name)
        {
            JToken token = outer?[name];
            if (token == null || token.Type == JTokenType.Null) token = inner?[name];
            return token?.Type == JTokenType.Null ? null : token;
        }

        private static int ResolveDmNoteSide(string value)
        {
            if (string.Equals(value, "vertical", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(value, "horizontal", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        private static string ReadString(JObject p, string name, string fallback)
            => ReadString(p, null, name, fallback);

        private static string ReadString(JObject outer, JObject inner, string name, string fallback)
        {
            JToken token = ReadDmNoteToken(outer, inner, name);
            return token == null || token.Type == JTokenType.Null ? fallback : token.ToString();
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
