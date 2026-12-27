// Profile packages (.jkv): a shareable archive of one profile plus the images/videos it uses
// / 配置包（.jkv）：单个配置 + 其用到的图片/视频的可分享归档
//
// Why a package at all: a profile JSON is useless on another machine. It references image and video
// files by name, and those live under CustomImages\ — so "here is my layout" meant "here is a JSON,
// plus go find these nine PNGs yourself". A .jkv is a ZIP holding the profile JSON, a small info
// entry, and every asset the profile references, with the node paths already rewritten to plain
// file names so they resolve against the importer's own CustomImages\.
// 为什么要配置包：配置 JSON 换台机器就没用了。它按文件名引用图片/视频，而那些文件在
// CustomImages\ 下——于是「这是我的布局」实际等于「这是一个 JSON，另外九个 PNG 你自己找」。
// .jkv 是一个 ZIP，内含配置 JSON、一小段信息条目、以及配置引用的全部资源，且节点路径已改写为
// 纯文件名，故在导入方的 CustomImages\ 下即可解析。
//
// Resolution: node coordinates live on a 1080-tall reference canvas whose WIDTH is derived from the
// aspect ratio (CanvasWidth = Screen.width * 1080 / Screen.height). A layout authored on an
// ultrawide monitor is therefore stretched when opened on 16:9. The package records the export-time
// canvas width and import rescales X / Width / rain-offset X by the ratio — Y and Height need no
// scaling because the 1080 reference height is fixed by construction.
// 分辨率：节点坐标位于 1080 高的参考画布上，其宽度由宽高比推导（CanvasWidth = Screen.width *
// 1080 / Screen.height）。故在超宽屏上做的布局拿到 16:9 上会被拉伸。包内记录导出时的画布宽度，
// 导入时按比例缩放 X / 宽度 / 雨滴偏移 X——Y 与高度无需缩放，因为 1080 参考高度是构造上固定的。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;

using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    /// <summary>Package metadata entry (package.json inside the archive) / 包元数据条目（归档内
    /// 的 package.json）</summary>
    [Serializable]
    public class KvPackageInfo
    {
        public string Name = "";
        public string ModVersion = "";
        /// <summary>Canvas width at export time (see the file header). 0 = unknown/legacy, in which
        /// case the import skips rescaling rather than guessing. / 导出时的画布宽度（见文件头）。
        /// 0 = 未知/旧包，此时导入跳过缩放而非猜测。</summary>
        public float CanvasWidth;
        public int ScreenWidth;
        public int ScreenHeight;
        public string ExportedUtc = "";
    }

    public partial class KeyViewer
    {
        private const string PackageExtension = ".jkv";
        private const string PackageSettingsEntry = "settings.json";
        private const string PackageInfoEntry = "package.json";
        private const string PackageAssetsPrefix = "assets/";
        private const string PackageFontsPrefix = "fonts/";

        // Import limits are deliberately checked before extraction. A .jkv is user-supplied ZIP
        // data, so an unbounded entry count/expanded size is both a disk-exhaustion and zip-bomb
        // risk. The limits are generous for image/video layouts but finite. / 导入前先检查大小：
        // .jkv 是用户提供的 ZIP，无限制的条目数/展开体积会造成磁盘耗尽和 zip bomb。限制对图片/
        // 视频布局较宽松，但不是无限。
        private const long MaxPackageFileBytes = 512L * 1024L * 1024L;
        // Both directions share the expanded byte limit, enforced as data is copied.
        // 导入和导出共用展开上限，并在拷贝时实时统计。
        private const long MaxPackageExpandedBytes = 512L * 1024L * 1024L;
        private const long MaxPackageEntryBytes = 512L * 1024L * 1024L;
        private const long MaxPackageSettingsBytes = 32L * 1024L * 1024L;
        private const int MaxPackageEntries = 4096;
        /// <summary>Node / layer-group caps for an imported document. Aligned with the DmNote
        /// importer's 4096. / 导入文档的节点/图层组上限，与 DmNote 导入器的 4096 对齐。</summary>
        private const int MaxPackageNodes = 4096;
        private const int MaxPackageGroups = 64;

        private sealed class PackageImportTransaction : IDisposable
        {
            private sealed class StagedFile
            {
                public string StagedPath;
                public string FinalPath;
                public string FinalDirectory;
                public string FinalRoot;
                public bool IsFont;
                public bool IsDmNoteIcon;
            }

            private readonly string stagingRoot;
            private readonly List<StagedFile> stagedFiles = new List<StagedFile>();
            private readonly HashSet<string> stagedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<string> committedFiles = new List<string>();
            private readonly List<string> createdDirectories = new List<string>();
            /// <summary>Bytes ACTUALLY written so far, measured by the streaming copy below. The
            /// per-entry limit alone bounds one entry, not the package: an archive of many entries
            /// that each stay under it still fills the disk. MaxPackageExpandedBytes was checked on
            /// the EXPORT side against real file lengths, and on the IMPORT side only against the
            /// archive's own self-reported Length — metadata a crafted archive controls. Nothing was
            /// enforcing a running total on the bytes that really land on disk.
            /// 到目前为止**实际写出**的字节数，由下面的流式拷贝累加。单条上限只能限制**一个**条目，
            /// 限制不了整个包：许多各自不超限的条目加起来照样写满磁盘。MaxPackageExpandedBytes 在
            /// 导出侧是按真实文件长度校验的，导入侧却只拿归档**自报**的 Length——那是构造出来的归档
            /// 可以随意填的元数据。真正落盘的总字节数此前无人限制。
            /// </summary>
            private long totalExpandedBytes;
            private byte[] copyBuffer;
            private string profilePath;

            /// <summary>New font files actually installed; locally kept files do not require a rescan.
            /// / 实际安装的新字体数量，不含保留的本地同名文件。</summary>
            public int InstalledFontCount { get; private set; }

            public PackageImportTransaction() : this(Loader.ResolveModPath()) { }

            public PackageImportTransaction(string modPath, long textBytes = 0)
            {
                if (string.IsNullOrEmpty(modPath)) throw new InvalidOperationException("Mod path is unavailable");
                totalExpandedBytes = textBytes;
                stagingRoot = Path.Combine(modPath, ".jkv-staging", Guid.NewGuid().ToString("N"));
                // StageResource creates the directory with its first file. A settings-only
                // import needs write access to profiles, not to an unrelated staging folder.
            }

            public void Stage(ZipArchiveEntry entry, string category, string finalRoot, string prefix)
                => StageEntry(entry, category, finalRoot, prefix, CancellationToken.None);

            public void StageEntry(ZipArchiveEntry entry, string category, string finalRoot, string prefix, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                string relative = GetSafePackageRelativePath(entry.FullName, prefix);
                using (Stream source = entry.Open())
                    StageResource(source, category, finalRoot, relative, cancellation);
            }

            // Older versions left the Base64 text in the .svg. Never overwrite that file or
            // somebody's hand-edited artwork: publish a usable sibling for each distinct payload.
            public string StageDmNoteIcon(string imagesRoot, string stem, string extension, byte[] contents)
            {
                // Class names parsed by the importer contain no dots. The .raster suffix
                // keeps embedded images distinct from converted SVGs even in a flat .jkv.
                if (extension != "svg") stem += ".raster";
                string name = GetSafePackageRelativePath(PackageAssetsPrefix + stem + "." + extension, PackageAssetsPrefix);
                using (var source = new MemoryStream(contents, writable: false))
                {
                    for (int version = 1; version <= 1000; version++)
                    {
                        string candidate = version == 1 ? name
                            : stem + " (" + version.ToString(CultureInfo.InvariantCulture) + ")." + extension;
                        string relative = "dmnote-icons/" + candidate;
                        string path = GetSafePackageTargetPath(imagesRoot, relative);
                        if (File.Exists(path) && !FileMatchesContent(path, source)) continue;
                        StageResource(source, "assets", imagesRoot, relative, CancellationToken.None).IsDmNoteIcon = true;
                        return relative;
                    }
                }
                throw new IOException("Too many existing variants of DM Note icon " + name);
            }

            private StagedFile StageResource(Stream source, string category, string finalRoot, string relative,
                CancellationToken cancellation)
            {
                string finalPath = GetSafePackageTargetPath(finalRoot, relative);
                if (!stagedTargets.Add(finalPath)) throw new InvalidDataException($"Duplicate resource target: {relative}");

                string stagedPath = Path.Combine(stagingRoot, category, relative);
                string stagedDirectory = Path.GetDirectoryName(stagedPath);
                if (!string.IsNullOrEmpty(stagedDirectory)) Directory.CreateDirectory(stagedDirectory);
                // Count the bytes WE actually write, not the length the archive declares. The
                // expanded-size budget above is built from ZipArchiveEntry.Length, which comes from
                // the central directory — metadata the file itself supplies. An entry that declares
                // 1 byte and then inflates to hundreds of MB passes every check in ValidatePackage
                // and still gets written to disk, synchronously, on the main thread (a hard game
                // freeze), before moving into CustomImages\. KvImageLoader's 16 MB / 4096x4096
                // checks only apply at LOAD time and cannot save the write.
                // 统计**我们自己**写出的字节，而不是归档声明的长度。上面的展开体积预算由
                // ZipArchiveEntry.Length 累加而来，那来自中央目录——由文件本身提供的元数据。一个
                // 声明 1 字节、随后膨胀到数百 MB 的条目能通过 ValidatePackage 的每一项检查，
                // 仍会被同步写入磁盘（主线程硬冻结），再 move 进 CustomImages\。
                // KvImageLoader 的 16 MB / 4096x4096 只在**加载**时生效，救不了这次落盘。
                // Staging is sequential; reuse one buffer for the entire transaction.
                byte[] buffer = copyBuffer ?? (copyBuffer = new byte[64 * 1024]);
                using (FileStream target = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    CopyPackageBytes(source, target, buffer, MaxPackageEntryBytes,
                        MaxPackageExpandedBytes, ref totalExpandedBytes, cancellation);

                var file = new StagedFile
                {
                    StagedPath = stagedPath,
                    FinalPath = finalPath,
                    FinalDirectory = Path.GetDirectoryName(finalPath),
                    FinalRoot = finalRoot,
                    IsFont = string.Equals(category, "fonts", StringComparison.OrdinalIgnoreCase)
                };
                stagedFiles.Add(file);
                return file;
            }

            public void CommitProfile(string path, string contents)
            {
                if (profilePath != null) throw new InvalidOperationException("The transaction already committed a profile");
                string fullPath = Path.GetFullPath(path);
                // Snapshot whether a .corrupt backup for this name already exists. A failed import
                // must not delete the user's own safety copy.
                // 记录该名字下是否已存在 .corrupt 备份。失败的导入绝不能删掉用户自己的安全副本。
                corruptBackupIsOurs = !File.Exists(fullPath + ".corrupt");
                // The final move must not replace a file created after the name was chosen.
                // Record ownership only after that move succeeds, so rollback cannot delete it.
                // 最终移动不得覆盖并发创建的同名文件；移动成功后才登记归属，避免回滚误删。
                WriteProfileText(fullPath, contents, replaceExisting: false);
                profilePath = fullPath;
            }

            /// <summary>Targets that already existed locally and were therefore NOT overwritten.
            /// "Local file wins" is the right call, but it used to be completely silent: importing a
            /// shared layout whose key.png differs from the receiver's produced a profile pointing at
            /// the OLD image, with a clean log and a clean message — the single most common real
            /// .jkv failure. / 本地已存在、因而**未被覆盖**的目标。"本地优先"是对的，但此前完全
            /// 静默：导入的共享布局与接收方同名图片内容不同时，新配置会指向**旧图**，日志与提示都
            /// 干净——这是 .jkv 最常见的实际故障。</summary>
            public readonly List<string> SkippedLocalFiles = new List<string>();

            public void CommitFiles()
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    StagedFile file = stagedFiles[i];
                    // Recheck after staging as well: the destination directory may have been
                    // replaced by a link while the archive was being extracted.
                    GetSafePackageTargetPath(file.FinalRoot, file.FinalPath);
                    // Local files win. Stage every entry anyway, so a local file that disappears
                    // before commit still has a valid staged fallback. / 本地同名文件优先；仍然先
                    // 暂存每个条目，若本地文件在提交前消失仍有有效备份。
                    if (File.Exists(file.FinalPath))
                    {
                        if (file.IsDmNoteIcon)
                        {
                            using (var source = File.OpenRead(file.StagedPath))
                                if (!FileMatchesContent(file.FinalPath, source))
                                    throw new IOException("DM Note icon changed during import: " + file.FinalPath);
                        }
                        SkippedLocalFiles.Add(file.FinalPath);
                        continue;
                    }
                    EnsureDirectory(file.FinalDirectory);
                    File.Move(file.StagedPath, file.FinalPath);
                    committedFiles.Add(file.FinalPath);
                    if (file.IsFont) InstalledFontCount++;
                }
            }

            public void Rollback()
            {
                for (int i = committedFiles.Count - 1; i >= 0; i--)
                {
                    try { if (File.Exists(committedFiles[i])) File.Delete(committedFiles[i]); } catch { }
                }
                for (int i = createdDirectories.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (Directory.Exists(createdDirectories[i]) && Directory.GetFileSystemEntries(createdDirectories[i]).Length == 0)
                            Directory.Delete(createdDirectories[i]);
                    }
                    catch { }
                }
                try { if (!string.IsNullOrEmpty(profilePath) && File.Exists(profilePath)) File.Delete(profilePath); } catch { }
                // A failed SwitchProfile made LoadProfile back the target up as <name>.json.corrupt
                // before returning false. Rolling back only the .json left that orphan behind, so
                // every failed import littered the profile folder with a bogus backup.
                // 切换失败时 LoadProfile 会先把目标备份成 <name>.json.corrupt 再返回 false；
                // 回滚只删 .json 就会留下孤儿文件，每次失败导入都会在配置目录留下垃圾备份。
                //
                // BUT only when THIS import created that backup. The unique-name allocator checks
                // File.Exists(<name>.json) alone, so an import can land on a name whose .corrupt is
                // the user's own earlier safety copy — deleting it unconditionally threw away the
                // only remaining copy of a file that was already in trouble.
                // 但前提是**本次导入**创建了该备份。唯一名分配只检查 File.Exists(<name>.json)，
                // 因此导入可能落在一个其 .corrupt 正是用户自己早先安全副本的名字上——无条件删除
                // 会毁掉那个已经处于麻烦中的文件的仅存副本。
                if (!string.IsNullOrEmpty(profilePath) && corruptBackupIsOurs)
                {
                    try
                    {
                        string corrupt = profilePath + ".corrupt";
                        if (File.Exists(corrupt)) File.Delete(corrupt);
                    }
                    catch { }
                }
                TryDeleteDirectory(stagingRoot);
            }

            /// <summary>True when no &lt;name&gt;.json.corrupt existed before this import used the
            /// name, so any such file afterwards must have been created by our own LoadProfile.
            /// / 本次导入占用该名字之前不存在 &lt;name&gt;.json.corrupt，因此之后出现的任何此类文件
            /// 都必然是我们自己的 LoadProfile 创建的。</summary>
            private bool corruptBackupIsOurs;

            public void Dispose()
            {
                TryDeleteDirectory(stagingRoot);
            }

            private void EnsureDirectory(string directory)
            {
                if (string.IsNullOrEmpty(directory) || Directory.Exists(directory)) return;
                List<string> missing = new List<string>();
                string current = Path.GetFullPath(directory);
                while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
                {
                    missing.Add(current);
                    string parent = Path.GetDirectoryName(current);
                    if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                    current = parent;
                }
                Directory.CreateDirectory(directory);
                for (int i = missing.Count - 1; i >= 0; i--) createdDirectories.Add(missing[i]);
            }

            private static void TryDeleteDirectory(string path)
            {
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
                try { Directory.Delete(path, true); } catch { }
            }
        }

        /// <summary>Delete the shared &lt;mod&gt;\.jkv-staging\ parent once it is empty, and sweep
        /// GUID sub-folders left behind by a hard kill. Each failed import used to leave its GUID
        /// directory (up to the 2 GB expanded limit) on disk, and nothing ever collected it —
        /// the staging parent itself was never removed either, so an interrupted import leaked
        /// space permanently. / 在共享的 &lt;mod&gt;\.jkv-staging\ 变空时删除它，并清扫被强杀留下的
        /// GUID 子目录。每次失败导入都把自己的 GUID 目录（最多 2 GB 展开上限）留在磁盘上且无人
        /// 回收——staging 父目录本身也从不删除，因此一次中断的导入会永久泄漏空间。
        internal static void SweepStaleStaging()
        {
            try
            {
                string root = Path.Combine(Loader.ResolveModPath(), ".jkv-staging");
                if (!Directory.Exists(root)) return;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    try
                    {
                        TimeSpan age = DateTime.UtcNow - new DirectoryInfo(dir).LastWriteTimeUtc;
                        // 24h: a live import never lasts that long, and an interrupted one is
                        // worthless to the user either way. / 24 小时：一次活的导入不会持续那么久，
                        // 而中断的导入对用户本就毫无价值。
                        if (age > TimeSpan.FromHours(24)) TryDeleteStagingDir(dir);
                    }
                    catch (Exception e) { Loader.Warning($"KeyViewer: could not sweep the staging folder '{dir}': {e.Message}"); }
                }
                if (Directory.GetFileSystemEntries(root).Length == 0)
                {
                    try { Directory.Delete(root); }
                    catch (Exception e) { Loader.Warning($"KeyViewer: could not remove the staging folder: {e.Message}"); }
                }
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: staging sweep failed: {e.Message}");
            }
        }

        private static void TryDeleteStagingDir(string path)
        {
            try { Directory.Delete(path, true); } catch { }
        }

        /// <summary>Export the named profile (plus its assets) into ModPath\Packages\. / 把指定配置
        /// （连同资源）导出到 ModPath\Packages\。</summary>
        private void BeginPackageExport(string profileName)
            => BeginPackageExportCore(profileName, CanvasWidth, Screen.width, Screen.height);

        private void BeginPackageExportCore(string profileName, float canvasWidth, int screenWidth, int screenHeight)
        {
            if (IsPackageBusy) return;
            PackageExportPlan plan;
            try { plan = PreparePackageExport(profileName, canvasWidth, screenWidth, screenHeight); }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: could not prepare package export: {e.Message}");
                packageMessage = I18n.Tr("pkg_err_export") + " " + e.Message;
                return;
            }
            if (plan == null) { packageMessage = I18n.Tr("pkg_err_export"); return; }
            StartPackageJob(token => WritePackageArchive(plan, token), archive =>
            {
                archive.Publish();
                return string.Format(I18n.Tr("pkg_exported"), Path.GetFileName(plan.OutputPath));
            }, "pkg_err_export");
        }

        private sealed class PackageExportPlan
        {
            public string OutputPath;
            public string SettingsJson;
            public string InfoJson;
            public string ImagesRoot;
            public string FontsRoot;
            public Dictionary<string, string> Assets;
            public string FontFile;
            public long TextBytes;
        }

        private PackageExportPlan PreparePackageExport(string profileName, float canvasWidth, int screenWidth, int screenHeight)
        {
            // Make sure the file on disk matches what is in memory before archiving it — exporting a
            // profile whose last edit is still in the debounced save buffer would ship a stale
            // layout. / 归档前先确保磁盘文件与内存一致——若最后一次编辑还在去抖保存缓冲里，
            // 导出出去的会是过期布局。
            // OrdinalIgnoreCase: every other profile comparison is case-insensitive, and with a
            // plain Ordinal a differently-cased current profile skipped the flush and exported a
            // stale layout.
            // OrdinalIgnoreCase：其它所有配置名比较都不区分大小写，而用 Ordinal 时大小写不同的
            // 当前配置会跳过这次落盘、导出过期布局。
            try
            {
                if (string.Equals(profileName, Settings.CurrentProfile, StringComparison.OrdinalIgnoreCase))
                    SaveCurrentProfile();
            }
            catch (Exception e)
            {
                // A full disk / read-only folder here means the archive would ship a STALE layout —
                // worse than refusing. Previously the exception escaped into the IMGUI caller and
                // broke that frame's GUILayout stack with nothing visible on screen.
                // 此处磁盘满/只读意味着归档会导出**过期**布局——比拒绝更糟。此前异常逃逸进
                // IMGUI 调用方，打断该帧 GUILayout 栈且界面上毫无提示。
                Loader.Error($"KeyViewer: cannot save profile '{profileName}' before export: {e.Message}");
                lastSaveError = e.Message;
                return null;
            }
            string sourcePath = GetProfilePath(profileName);
            if (!File.Exists(sourcePath)) return null;

            string json;
            try
            {
                json = File.ReadAllText(sourcePath);
            }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: cannot read profile '{profileName}' for export: {e.Message}");
                return null;
            }
            ProfileData data;
            try
            {
                data = ReadProfileDocument(json);
            }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: cannot export profile '{profileName}': {e.Message}");
                return null;
            }
            // Rewrite asset references to bare file names and collect the files to bundle. Done on
            // the DESERIALIZED COPY, never on Settings.Data — mutating the live settings would point
            // the running overlay at nothing the moment the user exports. / 把资源引用改写为纯文件名
            // 并收集待打包文件。改动只作用于「反序列化出的副本」，绝不作用于 Settings.Data——改
            // 实时设置会让用户一按导出，正在运行的覆盖层就指向空。
            ValidatePackageLayout(data);
            string modPath = Loader.ResolveModPath();
            string imagesRoot = Path.GetFullPath(Path.Combine(modPath, "CustomImages"));
            string fontsRoot = Path.GetFullPath(Path.Combine(modPath, "CustomFont"));
            Dictionary<string, string> assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                CollectPackageAssets(data, imagesRoot, assets);
            }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: cannot collect package assets: {e.Message}");
                return null;
            }

            // Bundle the profile's custom font under fonts/: a "Custom: name" selection exists
            // only in the exporter's own CustomFont\, so without the file the recipient silently
            // falls back to another typeface. Game fonts and the bundled CJK/MapleStory fonts
            // exist on every install and are never packaged. / 把配置的自定义字体打包进
            // fonts/：「Custom: 名称」的选择项只存在于导出者自己的 CustomFont\，缺文件时接收方
            // 会静默回退到别的字体。游戏内字体与内置 CJK/MapleStory 字体每个安装都有，绝不打包。
            string fontSelection = data.FontName;
            if (string.IsNullOrWhiteSpace(fontSelection)
                && fontList != null
                && data.FontIndex >= 0 && data.FontIndex < fontList.Count)
                fontSelection = fontList[data.FontIndex].name; // legacy profiles that never stored FontName / 从未写过 FontName 的旧配置
            string fontFile = FindCustomFontFile(fontSelection, fontsRoot);
            if (fontFile != null) data.FontName = fontSelection;
            string settingsJson;
            string infoJson;
            long expandedBytes;
            {
                settingsJson = JsonConvert.SerializeObject(data, ProfileData.ProfileSerializer);
                // The limit is in BYTES (MaxPackageSettingsBytes, and the read side at Import
                // byte-counts the same file), but this gate counted CHARS — a string.MaxLength is
                // chars, and UTF-8 encodes BMP characters at 1-3 bytes, so a CJK-heavy profile
                // could serialize to up to 3× the limit and be REJECTED ON IMPORT by the very
                // check the export thought it had passed. The mirror of the round-51 read-side
                // fix. / 上限是**字节**（MaxPackageSettingsBytes，且读取侧 Import 对同一文件按
                // 字节计数），而这个闸数的是**字符**——string.Length 是字符数，UTF-8 对 BMP 字符
                // 编码为 1-3 字节，故一份 CJK 密集的配置最多能超限 3 倍，然后被导出方自以为通过
                // 的那个检查在导入时**拒绝**。这正是第 51 轮读取侧修复的镜像。
                long settingsBytes = System.Text.Encoding.UTF8.GetByteCount(settingsJson);
                if (settingsBytes > MaxPackageSettingsBytes)
                    throw new InvalidDataException("Profile settings exceed the package size limit");
                KvPackageInfo info = new KvPackageInfo
                {
                    Name = profileName,
                    ModVersion = typeof(KeyViewer).Assembly.GetName().Version?.ToString() ?? "",
                    CanvasWidth = canvasWidth,
                    ScreenWidth = screenWidth,
                    ScreenHeight = screenHeight,
                    ExportedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                };
                infoJson = JsonConvert.SerializeObject(info, Formatting.Indented);
                expandedBytes = settingsBytes + Encoding.UTF8.GetByteCount(infoJson);
                int entryCount = 2 + assets.Count + (fontFile == null ? 0 : 1);
                if (entryCount > MaxPackageEntries) throw new InvalidDataException("Profile package has too many entries");
            }

            return new PackageExportPlan
            {
                OutputPath = Path.Combine(PackagesDir, SanitizeFileName(profileName) + PackageExtension),
                SettingsJson = settingsJson,
                InfoJson = infoJson,
                ImagesRoot = imagesRoot,
                FontsRoot = fontsRoot,
                Assets = assets,
                FontFile = fontFile,
                TextBytes = expandedBytes
            };
        }

        private static PreparedPackageExport WritePackageArchive(PackageExportPlan plan, CancellationToken cancellation)
        {
            string tempPath = plan.OutputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var result = new PreparedPackageExport(tempPath, plan.OutputPath);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(tempPath));
                long total = plan.TextBytes;
                using (FileStream stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    WriteEntry(archive, PackageSettingsEntry, plan.SettingsJson);
                    cancellation.ThrowIfCancellationRequested();
                    WriteEntry(archive, PackageInfoEntry, plan.InfoJson);
                    byte[] buffer = plan.Assets.Count != 0 || plan.FontFile != null ? new byte[64 * 1024] : null;
                    foreach (KeyValuePair<string, string> pair in plan.Assets)
                        WriteFileEntry(archive, PackageAssetsPrefix + pair.Key, plan.ImagesRoot, pair.Value,
                            buffer, ref total, cancellation);
                    if (plan.FontFile != null)
                        WriteFileEntry(archive, PackageFontsPrefix + Path.GetFileName(plan.FontFile), plan.FontsRoot,
                            plan.FontFile, buffer, ref total, cancellation);
                }
                if (new FileInfo(tempPath).Length > MaxPackageFileBytes)
                    throw new InvalidDataException($"Package file exceeds {MaxPackageFileBytes} bytes");
                cancellation.ThrowIfCancellationRequested();
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private sealed class PreparedPackageExport : IDisposable
        {
            private readonly string tempPath;
            private readonly string outputPath;

            public PreparedPackageExport(string tempPath, string outputPath)
            {
                this.tempPath = tempPath;
                this.outputPath = outputPath;
            }

            public void Publish()
            {
                if (!File.Exists(outputPath)) File.Move(tempPath, outputPath);
                else
                {
                    try { File.Replace(tempPath, outputPath, null); }
                    catch (PlatformNotSupportedException) { File.Copy(tempPath, outputPath, true); }
                }
            }

            public void Dispose() { try { File.Delete(tempPath); } catch { } }
        }

        private static void CollectPackageAssets(ProfileData data, string imagesRoot, Dictionary<string, string> assets)
        {
            void CollectRainSprites(List<RainSpriteConfig> sprites)
            {
                if (sprites == null) return;
                foreach (RainSpriteConfig sprite in sprites)
                    if (sprite != null) sprite.Path = CollectAsset(sprite.Path, imagesRoot, assets);
            }

            // Include saved styles even when their switches are off: they can be enabled later.
            // 开关暂时关闭的样式也打包，避免接收方重新启用时丢图。
            data.OutlineImagePath = CollectAsset(data.OutlineImagePath, imagesRoot, assets);
            CollectRainSprites(data.RainSprites);
            if (data.CustomNodes == null) return;
            foreach (FmNode node in data.CustomNodes)
            {
                if (node == null) continue;
                node.ImagePath = CollectAsset(node.ImagePath, imagesRoot, assets);
                node.ImagePathPress = CollectAsset(node.ImagePathPress, imagesRoot, assets);
                node.ImagePathPressed = CollectAsset(node.ImagePathPressed, imagesRoot, assets);
                node.ImagePathRelease = CollectAsset(node.ImagePathRelease, imagesRoot, assets);
                if (!string.IsNullOrEmpty(node.DmNoteIconPath))
                    node.DmNoteIconPath = CollectAsset(node.DmNoteIconPath, imagesRoot, assets);
                node.VideoPath = CollectAsset(node.VideoPath, imagesRoot, assets);
                node.OutlineImagePath = CollectAsset(node.OutlineImagePath, imagesRoot, assets);
                CollectRainSprites(node.RainSprites);
            }
        }

        /// <summary>Rewrite one asset reference to its bare file name and register the source file.
        /// Anything that cannot be bundled is BLANKED: a shareable .jkv must not carry a reference
        /// that leaks the exporter's local directory layout, nor silently point at a resource the
        /// recipient cannot possibly have. / 把一处资源引用改写为纯文件名并登记源文件。任何无法
        /// 打包的内容一律**置空**：可分享的 .jkv 既不该携带泄露导出方本机目录结构的引用，也不该
        /// 悄悄指向接收方根本不可能拥有的资源。</summary>
        private static string CollectAsset(string path, string imagesRoot, Dictionary<string, string> assets)
        {
            if (string.IsNullOrWhiteSpace(path)) return path ?? "";
            string resolved = FindPackageExportResource(imagesRoot, path, PackageAssetsPrefix);
            if (resolved == null)
            {
                Loader.Warning($"KeyViewer: export did not find an eligible CustomImages file for '{path}'");
                return "";
            }
            string fileName = Path.GetFileName(resolved);
            if (string.IsNullOrEmpty(fileName)) return "";
            // The same file may be referenced through different relative paths; that is safe to
            // de-duplicate. Two DIFFERENT files with the same basename are not: exporting both
            // under one entry would make the imported profile point at the wrong resource.
            // 同一文件经不同相对路径引用可去重；不同文件同名则不能静默合并，否则接收方会引用错资源。
            if (assets.TryGetValue(fileName, out string existing))
            {
                StringComparison comparison = Path.DirectorySeparatorChar == '\\'
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (!string.Equals(existing, resolved, comparison))
                    throw new InvalidDataException($"Asset basename collision: {existing} and {resolved}");
                return fileName;
            }
            assets[fileName] = resolved;
            return fileName;
        }

        private static string FindPackageExportResource(string root, string path, string prefix)
        {
            try
            {
                string relative = path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0) return null;
                // Export is intentionally confined to the resource directory even if the local
                // runtime can resolve files elsewhere. / 导出只从资源目录取文件。
                string fullPath = GetSafePackageTargetPath(root, relative);
                GetSafePackageRelativePath(prefix + Path.GetFileName(fullPath), prefix);
                return File.Exists(fullPath) ? fullPath : null;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidDataException || e is IOException
                || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>Resolve a "Custom: name" font selection to its file under CustomFont\ (either
        /// extension tried). Non-custom selections and missing files return null — the caller then
        /// bundles nothing. / 把「Custom: 名称」的字体选择解析为 CustomFont\ 下的文件（尝试两种
        /// 扩展名）。非自定义选择或缺文件返回 null——调用方即不打包字体。</summary>
        private static string FindCustomFontFile(string fontSelection, string fontsRoot)
        {
            if (string.IsNullOrWhiteSpace(fontSelection)) return null;
            const string customPrefix = "Custom: ";
            if (!fontSelection.StartsWith(customPrefix, StringComparison.Ordinal)) return null;
            string name = fontSelection.Substring(customPrefix.Length).Trim();
            if (string.IsNullOrEmpty(name)) return null;
            // The font catalogue names files in the root CustomFont directory by their stems.
            // 字体列表用 CustomFont 顶层文件的主文件名表示字体。
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
            {
                Loader.Warning($"KeyViewer: export skipped the font '{fontSelection}' — the name is not a plain file name");
                return null;
            }
            return FindPackageExportResource(fontsRoot, name + ".ttf", PackageFontsPrefix)
                ?? FindPackageExportResource(fontsRoot, name + ".otf", PackageFontsPrefix);
        }

        private static void WriteEntry(ZipArchive archive, string name, string content)
        {
            // Fully qualified: UnityEngine also declares a CompressionLevel enum, so the bare name is
            // ambiguous. / 全限定：UnityEngine 也声明了 CompressionLevel 枚举，裸名有歧义。
            ZipArchiveEntry entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
            using (Stream s = entry.Open())
            using (StreamWriter w = new StreamWriter(s, new System.Text.UTF8Encoding(false)))
                w.Write(content ?? "");
        }

        private static void WriteFileEntry(ZipArchive archive, string name, string sourceRoot, string sourcePath,
            byte[] buffer, ref long total, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            // A source can change into a link after the plan was built on the game thread.
            GetSafePackageTargetPath(sourceRoot, sourcePath);
            using (FileStream source = File.OpenRead(sourcePath))
            {
                if (source.Length > MaxPackageEntryBytes || source.Length > MaxPackageExpandedBytes - total)
                    throw new InvalidDataException($"Resource exceeds the remaining package budget: {name}");
                ZipArchiveEntry entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
                using (Stream target = entry.Open())
                    CopyPackageBytes(source, target, buffer, MaxPackageEntryBytes, MaxPackageExpandedBytes, ref total, cancellation);
            }
        }

        private static void CopyPackageBytes(Stream source, Stream target, byte[] buffer, long entryLimit,
            long totalLimit, ref long total, CancellationToken cancellation)
        {
            long written = 0;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                int read = source.Read(buffer, 0, buffer.Length);
                if (read == 0) break;
                if (read > entryLimit - written || read > totalLimit - total)
                    throw new InvalidDataException("Package expands beyond the safety limit");
                cancellation.ThrowIfCancellationRequested();
                target.Write(buffer, 0, read);
                written += read;
                total += read;
            }
        }

        /// <summary>Every package currently in ModPath\Packages\, newest first. / ModPath\Packages\ 下
        /// 现有的全部包，最新在前。</summary>
        private List<string> ListProfilePackages()
        {
            List<string> result = new List<string>();
            try
            {
                if (!Directory.Exists(PackagesDir)) return result;
                foreach (FileInfo file in new DirectoryInfo(PackagesDir).EnumerateFiles("*" + PackageExtension)
                    .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                    result.Add(Path.GetFileNameWithoutExtension(file.Name));
            }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: cannot list packages: {e.Message}");
            }
            return result;
        }

        /// <summary>Prepare a package in the background, then install and activate it on the game thread.
        /// / 后台准备配置包，再在游戏线程安装资源和激活配置。</summary>
        private sealed class PendingPackageMigration
        {
            public readonly string Name;
            public readonly byte[] Identity;

            public PendingPackageMigration(string name, byte[] identity)
            {
                Name = name;
                Identity = identity;
            }
        }

        private PendingPackageMigration pendingPackageMigration;

        private void BeginPackageImport(string packageName)
        {
            if (IsPackageBusy) return;
            if (pendingPackageMigration != null) DismissProfileMigrationChoice();
            BeginPackageImportCore(packageName, null);
        }

        private void ResumePackageMigration(ProfileMigrationChoice choice)
        {
            if (IsPackageBusy) return;
            PendingPackageMigration pending = pendingPackageMigration;
            DismissProfileMigrationChoice();
            BeginPackageImportCore(pending.Name, choice, pending.Identity);
        }

        private void BeginPackageImportCore(string packageName, ProfileMigrationChoice? choice, byte[] expectedIdentity = null)
        {
            if (metadataLoadError != null)
            {
                packageMessage = string.Format(I18n.Tr("pkg_err_failed"), metadataLoadError);
                return;
            }
            string modPath = Loader.ResolveModPath();
            string packagePath = Path.Combine(PackagesDir, packageName + PackageExtension);
            var settingsAtStart = Settings;
            var dataAtStart = Settings.Data;
            string profileAtStart = Settings.CurrentProfile;
            StartPackageJob(token => choice.HasValue
                ? PreparePackageImportCore(packagePath, modPath, token, choice, expectedIdentity)
                : PreparePackageImport(packagePath, modPath, token), pending =>
            {
                if (!ReferenceEquals(Settings, settingsAtStart) || !ReferenceEquals(Settings.Data, dataAtStart)
                    || Settings.CurrentProfile != profileAtStart || Loader.ResolveModPath() != modPath)
                    return I18n.Tr("pkg_profile_changed");
                if (pending.MigrationIdentity != null)
                {
                    pendingPackageMigration = new PendingPackageMigration(packageName, pending.MigrationIdentity);
                    pendingMigrationProfile = packageName + PackageExtension;
                    migrationCopyChoice = ProfileMigrationChoice.KeepExisting;
                    return "";
                }
                float destinationCanvasWidth = pending.Info?.CanvasWidth > 0f ? CanvasWidth : 0f;
                return ApplyPackageImport(packageName, pending, destinationCanvasWidth);
            }, "pkg_err_failed");
        }

        private sealed class PreparedPackageImport : IDisposable
        {
            public ProfileData Data;
            public KvPackageInfo Info;
            public PackageImportTransaction Transaction;
            public List<string> Warnings;
            public byte[] MigrationIdentity;
            public void Dispose() => Transaction?.Dispose();
        }

        private static PreparedPackageImport PreparePackageImport(string packagePath, string modPath, CancellationToken cancellation)
            => PreparePackageImportCore(packagePath, modPath, cancellation, null, null);

        private static PreparedPackageImport PreparePackageImportCore(string packagePath, string modPath,
            CancellationToken cancellation, ProfileMigrationChoice? choice, byte[] expectedIdentity)
        {
            PackageImportTransaction transaction = null;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                using (FileStream stream = File.OpenRead(packagePath))
                {
                    if (stream.Length > MaxPackageFileBytes)
                        throw new InvalidDataException($"Package file exceeds {MaxPackageFileBytes} bytes");
                    if (choice.HasValue && !ReadPackageIdentity(stream, cancellation).SequenceEqual(expectedIdentity))
                        throw new InvalidDataException(I18n.Tr("pkg_source_changed"));
                    using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                    ValidatePackageArchive(archive);
                    ZipArchiveEntry settingsEntry = archive.Entries.FirstOrDefault(e =>
                        string.Equals((e.FullName ?? "").Replace('\\', '/'), PackageSettingsEntry, StringComparison.OrdinalIgnoreCase));
                    if (settingsEntry == null) throw new InvalidDataException("Package settings.json is missing");
                    string json = ReadPackageEntryTextCore(settingsEntry, MaxPackageSettingsBytes, cancellation, out long settingsBytes);
                    // Detached DTO and value-type fields only. Unity objects are touched at apply.
                    var warnings = new List<string>();
                    var imported = ReadProfileDocumentCore(json, out ProfilePanelPositions positions, warnings.Add);
                    // Element caps, matching the DmNote importer. EnsureCustomNodes' limits are
                    // PER GROUP, so a package that simply declares hundreds of distinct GroupIds
                    // walked straight past them: the group lookup is a full list scan, giving
                    // O(nodes × groups) — billions of comparisons that hang the process — and the
                    // unbound-decoration loop has no cap at all, so it could create tens of
                    // thousands of GameObjects and textures.
                    // 元素数量上限，与 DmNote 导入器一致。EnsureCustomNodes 的限制是**按组**计数，
                    // 声明数百个不同 GroupId 的包可以完全绕过：组查找是全表扫描，构成
                    // O(节点 × 组)——十亿级比较足以卡死进程；而未绑定装饰节点循环根本没有上限，
                    // 可以创建数万个 GameObject 与贴图。
                    ValidatePackageLayout(imported);

                    KvPackageInfo info = ReadPackageInfo(archive, cancellation, out long infoBytes);
                    // A 1.7.2 header identifies the exporter; it cannot settle either migration.
                    // 1.7.2 的包头仅说明导出版本，两项迁移仍需分别确认。
                    bool exportedBy172 = info?.ModVersion == "1.7.2.0";
                    bool needsLegacyChoice = exportedBy172 && ProfileMigrationNeedsChoice(imported, positions);
                    if (needsLegacyChoice)
                    {
                        if (!choice.HasValue)
                            return new PreparedPackageImport { MigrationIdentity = ReadPackageIdentity(stream, cancellation) };
                        ApplyProfileMigrationChoice(imported, positions, choice.Value);
                    }
                    else
                    {
                        if (choice.HasValue) throw new InvalidDataException(I18n.Tr("pkg_source_changed"));
                        RequireProfileMigrationOrigin(imported, positions);
                        ApplyProfileValueMigrations(imported, positions);
                    }
                    transaction = new PackageImportTransaction(modPath, settingsBytes + infoBytes);
                    string bundledFont = StagePackageResources(archive, transaction, modPath, cancellation);
                    // The 1.7.2 writer bundled just the selected custom font, even for an index-only
                    // profile. Its numeric index refers to the sender's font list.
                    if (exportedBy172 && string.IsNullOrWhiteSpace(imported.FontName)
                        && bundledFont != null)
                        imported.FontName = "Custom: " + bundledFont;
                    cancellation.ThrowIfCancellationRequested();
                    return new PreparedPackageImport { Data = imported, Info = info, Transaction = transaction, Warnings = warnings };
                }
            }
            catch
            {
                transaction?.Dispose();
                throw;
            }
        }

        private static byte[] ReadPackageIdentity(FileStream stream, CancellationToken cancellation)
        {
            // Bind choices to the exact archive, including its resources. / 选择只适用于同一份完整包。
            long position = stream.Position;
            stream.Position = 0;
            using (var hash = SHA256.Create())
            {
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int read = stream.Read(buffer, 0, buffer.Length);
                    if (read == 0) break;
                    hash.TransformBlock(buffer, 0, read, buffer, 0);
                }
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                stream.Position = position;
                return hash.Hash;
            }
        }

        private string ApplyPackageImport(string packageName, PreparedPackageImport pending, float destinationCanvasWidth)
        {
            var imported = pending.Data;
            var info = pending.Info;
            var transaction = pending.Transaction;
            bool success = false;
            try
            {
                if (metadataLoadError != null) throw new IOException(metadataLoadError);
                foreach (string warning in pending.Warnings) Loader.Warning(warning);
                AdaptPackageToResolution(imported, info, destinationCanvasWidth);
                string baseName = string.IsNullOrWhiteSpace(info?.Name) ? packageName : info.Name;
                string newName = MakeUniqueProfileName(baseName);

                imported.SyncListsToArrays();
                // PreparePackageImport has checked provenance and applied value migrations before
                // stamping. Do not stamp raw package data here: serializing constructor-added position
                // fields first would lose the field-presence evidence used by those migrations.
                // Prepare 已先校验来源、完成值迁移再盖戳；不能在这里先写原始数据再交给加载器猜。
                Directory.CreateDirectory(ProfileDir);
                string profilePath = GetProfilePath(newName);
                // Don't publish a profile before its referenced resources are installed.
                transaction.CommitFiles();
                transaction.CommitProfile(profilePath, JsonConvert.SerializeObject(imported, ProfileData.ProfileSerializer));
                ActivateImportedProfile(newName);

                success = true;
                if (transaction.InstalledFontCount > 0)
                {
                    // Bake only after activation succeeds, so rollback never leaves an atlas
                    // registered for a deleted font. Apply the new font to the existing texts.
                    try { RescanCustomFontsAfterImport(); UpdateAllFonts(); }
                    catch (Exception e) { Loader.Error($"KeyViewer: could not refresh imported fonts: {e.Message}"); }
                }
                string message = string.Format(I18n.Tr("pkg_imported"), newName);
                if (transaction != null && transaction.SkippedLocalFiles.Count > 0)
                {
                    // Surface what "local file wins" cost the user, in the dialog itself.
                    foreach (string skipped in transaction.SkippedLocalFiles)
                        Loader.Warning($"KeyViewer: import kept the local '{skipped}' instead of the packaged one");
                    message += " " + string.Format(I18n.Tr("pkg_imported_skipped_local"),
                        transaction.SkippedLocalFiles.Count);
                }
                return message;
            }
            finally
            {
                if (!success) transaction.Rollback();
            }
        }

        private static KvPackageInfo ReadPackageInfo(ZipArchive archive, CancellationToken cancellation, out long bytesRead)
        {
            bytesRead = 0;
            try
            {
                ZipArchiveEntry entry = archive.Entries.FirstOrDefault(e =>
                    string.Equals((e.FullName ?? "").Replace('\\', '/'), PackageInfoEntry, StringComparison.OrdinalIgnoreCase));
                if (entry == null) return null;
                string json = ReadPackageEntryTextCore(entry, 256L * 1024L, cancellation, out bytesRead);
                return JsonConvert.DeserializeObject<KvPackageInfo>(json);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // A malformed info entry is not a reason to reject a package whose settings parsed —
                // the import just loses resolution adaptation. / 信息条目损坏不应让设置已解析成功的
                // 包被拒绝——导入只是失去分辨率适配。
                return null;
            }
        }

        private static void ValidatePackageLayout(ProfileData profile)
        {
            if (profile.CustomNodes.Count > MaxPackageNodes)
                throw new InvalidDataException($"Package has {profile.CustomNodes.Count} nodes (limit {MaxPackageNodes})");
            if (profile.LayerGroups.Count > MaxPackageGroups)
                throw new InvalidDataException($"Package has {profile.LayerGroups.Count} layer groups (limit {MaxPackageGroups})");
        }

        private static void ValidatePackageArchive(ZipArchive archive)
        {
            if (archive == null) throw new InvalidDataException("Package archive is null");
            if (archive.Entries.Count > MaxPackageEntries)
                throw new InvalidDataException($"Package contains too many entries ({archive.Entries.Count})");

            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expanded = 0;
            bool foundSettings = false;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = (entry.FullName ?? "").Replace('\\', '/');
                if (string.IsNullOrEmpty(name) || !names.Add(name))
                    throw new InvalidDataException($"Package contains an empty or duplicate entry name: {name}");

                long length;
                try { length = entry.Length; }
                catch (Exception e) { throw new InvalidDataException($"Cannot inspect package entry '{name}': {e.Message}", e); }
                if (length < 0 || length > MaxPackageEntryBytes)
                    throw new InvalidDataException($"Package entry is too large: {name}");
                if (length > MaxPackageExpandedBytes - expanded)
                    throw new InvalidDataException("Package expanded size exceeds the safety limit");
                expanded += length;

                if (string.Equals(name, PackageSettingsEntry, StringComparison.OrdinalIgnoreCase))
                {
                    if (length > MaxPackageSettingsBytes) throw new InvalidDataException("Package settings entry is too large");
                    foundSettings = true;
                }
                if (name.StartsWith(PackageAssetsPrefix, StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith(PackageFontsPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(entry.Name))
                        GetSafePackageRelativePath(name, name.StartsWith(PackageAssetsPrefix, StringComparison.OrdinalIgnoreCase)
                            ? PackageAssetsPrefix : PackageFontsPrefix);
                }
            }
            if (!foundSettings) throw new InvalidDataException("Package settings.json is missing");
        }

        private static string GetSafePackageRelativePath(string fullName, string prefix)
        {
            string normalized = (fullName ?? "").Replace('\\', '/');
            if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Package entry is outside its resource prefix: {fullName}");
            string relative = normalized.Substring(prefix.Length);
            if (string.IsNullOrWhiteSpace(relative) || relative.StartsWith("/", StringComparison.Ordinal))
                throw new InvalidDataException($"Invalid package entry path: {fullName}");

            string[] parts = relative.Split('/');
            // The exporter only ever produces FLAT file names. A nested path multiplies the
            // landing surface for no benefit and widens the reparse-point question below, so
            // refuse anything with a separator.
            // 导出器只会产生**扁平**文件名。嵌套路径不带来任何好处，却成倍放大落点面与下面的
            // 重解析点问题，因此拒绝任何含分隔符的路径。
            if (parts.Length != 1)
                throw new InvalidDataException($"Package entry must be a plain file name: {fullName}");
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part) || part == "." || part == ".." || part.IndexOf(':') >= 0 || part.IndexOf('\0') >= 0)
                    throw new InvalidDataException($"Invalid package entry path: {fullName}");
                if (IsWindowsReservedName(part))
                    // "NUL.txt" is not a file: File.Exists says TRUE for it on Windows, so the
                    // duplicate check passes and FileMode.CreateNew then "succeeds" against the
                    // null device — the entry silently vanishes from the import.
                    // 「NUL.txt」不是文件：Windows 上 File.Exists 对它返回 TRUE，于是重名检查通过，
                    // 而 FileMode.CreateNew 又对空设备「成功」——该条目从导入中静默消失。
                    throw new InvalidDataException($"Package entry uses a reserved device name: {part}");
                if (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal))
                    // Windows silently strips trailing dots/spaces, so "key.png " and "key.png"
                    // collide on disk while the duplicate check sees them as distinct.
                    // Windows 会静默去掉结尾的点/空格，于是「key.png 」与「key.png」在磁盘上冲突，
                    // 而重名检查却认为它们不同。
                    throw new InvalidDataException($"Package entry has a trailing dot or space: {part}");
            }
            return parts[0];
        }

        /// <summary>Windows reserved device names, with or without an extension and ignoring case.
        /// / Windows 保留设备名，带或不带扩展名、不区分大小写。</summary>
        private static bool IsWindowsReservedName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            int dot = fileName.IndexOf('.');
            string stem = dot < 0 ? fileName : fileName.Substring(0, dot);
            switch (stem.ToUpperInvariant())
            {
                case "CON": case "PRN": case "AUX": case "NUL":
                case "COM1": case "COM2": case "COM3": case "COM4": case "COM5":
                case "COM6": case "COM7": case "COM8": case "COM9":
                case "LPT1": case "LPT2": case "LPT3": case "LPT4": case "LPT5":
                case "LPT6": case "LPT7": case "LPT8": case "LPT9":
                    return true;
                default:
                    return false;
            }
        }

        private static string GetSafePackageTargetPath(string root, string relative)
        {
            string rootFull = Path.GetFullPath(root);
            string target = Path.GetFullPath(Path.Combine(rootFull, relative));
            string rootPrefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!target.StartsWith(rootPrefix, StringComparison.Ordinal))
                throw new InvalidDataException($"Package entry escapes its target directory: {relative}");

            // Checking the file alone misses a linked CustomImages/CustomFonts root (including
            // when the new file does not exist yet). Check every component through that root.
            // 只检查文件会漏过目录本身是 junction 的情况；连同目标根目录一起检查。
            string current = target;
            string rootBoundary = rootPrefix.TrimEnd(Path.DirectorySeparatorChar);
            while (current != null)
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException($"Package target is a link: {relative}");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                if (string.Equals(current.TrimEnd(Path.DirectorySeparatorChar), rootBoundary,
                    StringComparison.Ordinal)) break;
                current = Path.GetDirectoryName(current);
            }
            return target;
        }

        /// <summary>Read a text entry with a HARD byte ceiling that is enforced *while* reading.
        ///
        /// The previous version checked `entry.Length` (the central-directory value the package
        /// itself declares) and then called ReadToEnd(), only testing `text.Length` afterwards — too
        /// late, because the whole thing is already materialised. An entry declaring 1 byte and
        /// inflating to 2 GB therefore passed the check and took ~4 GB of managed heap (UTF-16)
        /// before anything noticed. The settings entry is read FIRST, before any asset is staged,
        /// so this was the cheapest way to kill the process.
        ///
        /// Note the old post-hoc comparison was also off by up to 2x: it compared a CHARACTER
        /// count against a BYTE limit.
        /// 读取文本条目，且在**读取过程中**强制字节上限。
        ///
        /// 旧版先检查 `entry.Length`（由包自身声明的中央目录值），再 `ReadToEnd()`，事后才测
        /// `text.Length`——为时已晚，因为整份内容此时已物化。一个声明 1 字节、膨胀出 2GB 的条目
        /// 因此能通过检查，并在任何人察觉之前占用约 4GB 托管堆（UTF-16）。settings 条目是**最先**
        /// 读取的（早于任何资源落盘），故这是最廉价的进程击杀路径。
        ///
        /// 注：旧的事后比较还最多差 2 倍——拿**字符**数去比**字节**上限。
        /// </summary>
        private static string ReadPackageEntryTextCore(ZipArchiveEntry entry, long maxBytes,
            CancellationToken cancellation, out long bytesRead)
        {
            bytesRead = 0;
            if (entry == null) return null;
            if (entry.Length < 0 || entry.Length > maxBytes)
                throw new InvalidDataException("Package text entry exceeds the safety limit");
            byte[] buffer = new byte[64 * 1024];
            using (MemoryStream sink = new MemoryStream())
            using (Stream s = entry.Open())
            {
                CopyPackageBytes(s, sink, buffer, maxBytes, maxBytes, ref bytesRead, cancellation);
                return DecodePackageText(sink.GetBuffer(), (int)sink.Length);
            }
        }

        private static string DecodePackageText(byte[] bytes, int length)
        {
            if (length == 0) return string.Empty;
            // Match StreamReader's default: detect and strip a UTF-8/UTF-16 BOM, otherwise UTF-8.
            // 与 StreamReader 默认一致：识别并去掉 UTF-8/UTF-16 BOM，否则按 UTF-8 解码。
            if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, length - 3);
            if (length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, length - 2);
            if (length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, length - 2);
            return Encoding.UTF8.GetString(bytes, 0, length);
        }


        private static string StagePackageResources(ZipArchive archive, PackageImportTransaction transaction,
            string modPath, CancellationToken cancellation)
        {
            string assetsDir = Path.Combine(modPath, "CustomImages");
            string fontsDir = Path.Combine(modPath, "CustomFont");
            string bundledFont = null;
            int fontCount = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancellation.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string name = entry.FullName.Replace('\\', '/');
                if (name.StartsWith(PackageAssetsPrefix, StringComparison.OrdinalIgnoreCase))
                    transaction.StageEntry(entry, "assets", assetsDir, PackageAssetsPrefix, cancellation);
                else if (name.StartsWith(PackageFontsPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    transaction.StageEntry(entry, "fonts", fontsDir, PackageFontsPrefix, cancellation);
                    string extension = Path.GetExtension(entry.Name);
                    if (extension.Equals(".ttf", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".otf", StringComparison.OrdinalIgnoreCase))
                    {
                        fontCount++;
                        bundledFont = Path.GetFileNameWithoutExtension(name.Substring(PackageFontsPrefix.Length));
                    }
                }
            }
            return fontCount == 1 ? bundledFont : null;
        }

        /// <summary>Rescale the imported layout from the export-time aspect ratio to the current one.
        /// / 把导入的布局从导出时的宽高比缩放到当前宽高比。</summary>
        private static void AdaptPackageToResolution(ProfileData data, KvPackageInfo info, float canvasWidth)
        {
            if (data?.CustomNodes == null || info == null || info.CanvasWidth <= 0f
                || Mathf.Approximately(info.CanvasWidth, canvasWidth)) return;
            float scale = canvasWidth / info.CanvasWidth;
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f) return;
            // Clamp: a corrupt CanvasWidth (say 1e-6) would otherwise fling every node off-canvas,
            // and a layout that far out of range has no correct interpretation to preserve. /
            // 钳制：损坏的 CanvasWidth（比如 1e-6）否则会把所有节点甩出画布，而差距如此之大的布局
            // 本就没有可保留的正确解释。
            scale = Mathf.Clamp(scale, 0.1f, 10f);
            for (int i = 0; i < data.CustomNodes.Count; i++)
            {
                FmNode n = data.CustomNodes[i];
                if (n == null) continue;
                // Only the horizontal axis is aspect-dependent; the reference HEIGHT is a fixed
                // 1080, so Y/Height must stay untouched or every layout would grow vertically. /
                // 只有水平轴与宽高比相关；参考「高度」固定为 1080，故 Y/高度必须保持不动，否则每个
                // 布局都会在竖直方向被放大。
                n.X *= scale;
                n.Width *= scale;
                n.RainOffsetX *= scale;
                // The ghost rain's horizontal offset feeds the SAME alignment math as RainOffsetX
                // (RawRain.OffsetXOverride) and lives on the same aspect-dependent axis; leaving it
                // unscaled meant a package exported at 16:9 and imported at 4:3 kept the normal
                // trail aligned while the ghost trail hung at the old offset — a horizontal
                // misalignment that looks like a bug in the recipient's layout.
                // 鬼雨的水平偏移与 RainOffsetX 走**同一套**对齐数学（RawRain.OffsetXOverride），
                // 且位于同一条与宽高比相关的轴上；不缩放意味着 16:9 导出、4:3 导入的包里普通轨迹
                // 对齐了，鬼雨轨迹却悬在旧偏移上——一种看起来像接收方布局坏掉的水平错位。
                n.GhostRainOffsetX *= scale;
            }
        }

        /// <summary>A profile name that no existing profile uses / 一个现有配置都未使用的配置名</summary>
        private string MakeUniqueProfileName(string baseName)
        {
            string clean = SanitizeFileName(string.IsNullOrWhiteSpace(baseName) ? "Package" : baseName.Trim());
            var used = new HashSet<string>(GetProfileFiles().Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            used.Add(SanitizeFileName(Settings.CurrentProfile));
            if (Settings.ProfileNames != null)
                foreach (string p in Settings.ProfileNames)
                    if (!string.IsNullOrWhiteSpace(p)) used.Add(SanitizeFileName(p));
            if (!used.Contains(clean)) return clean;
            for (int i = 2; i <= 1000; i++)
            {
                string candidate = clean + " (" + i.ToString(CultureInfo.InvariantCulture) + ")";
                if (!used.Contains(candidate)) return candidate;
            }
            throw new IOException("Could not allocate a unique profile name");
        }

        /// <summary>Directory holding exported packages / 导出包所在目录</summary>
        private static string PackagesDir
        {
            get
            {
                if (packagesDir == null)
                {
                    packagesDir = Path.Combine(Loader.ResolveModPath(), "Packages");
                }
                return packagesDir;
            }
        }
        private static string packagesDir;
    }
}
