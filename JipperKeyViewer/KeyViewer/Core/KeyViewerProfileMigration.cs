using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private string pendingMigrationProfile;
        private ProfileMigrationChoice migrationCopyChoice;

        [Flags]
        private enum ProfileMigrationChoice
        {
            KeepExisting = 0,
            LegacyFootSlots = 1,
            LegacyPanelY = 2
        }

        // Valid JSON with unknown provenance is not corrupt. / 来源不明不等于损坏。
        private sealed class ProfileMigrationChoiceRequiredException : Exception
        {
            internal ProfileMigrationChoiceRequiredException()
                : base(I18n.Tr("profile_migration_unknown")) { }
        }

        private static bool HasRootProperty(string json, string propertyName)
        {
            if (string.IsNullOrEmpty(json)) return false;
            return JObject.Parse(json).GetValue(propertyName, StringComparison.OrdinalIgnoreCase) != null;
        }

        private readonly struct ProfilePanelPositions
        {
            public readonly bool HasFields;
            public readonly bool HasKpsY;
            public readonly bool HasTotalY;

            public ProfilePanelPositions(JObject root)
            {
                JToken kps = root.GetValue(nameof(ProfileData.FullKpsPosition), StringComparison.OrdinalIgnoreCase);
                JToken total = root.GetValue(nameof(ProfileData.FullTotalPosition), StringComparison.OrdinalIgnoreCase);
                HasFields = kps != null || total != null;
                HasKpsY = HasStoredY(kps);
                HasTotalY = HasStoredY(total);
            }

            private static bool HasStoredY(JToken position)
            {
                if (!(position is JObject vector) || !(vector["y"] is JValue y)) return false;
                string text = Convert.ToString(y.Value, CultureInfo.InvariantCulture);
                return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    && !float.IsNaN(value) && !float.IsInfinity(value);
            }
        }

        private static ProfileData ReadProfileDocument(string json)
            => ReadProfileDocumentCore(json, out _, Loader.Warning);

        private static ProfileData ReadProfileDocumentCore(string json, out ProfilePanelPositions positions,
            Action<string> warn)
        {
            // Count must belong to the root; a nested FmNode.Count cannot validate the document.
            var root = JObject.Parse(json);
            if (root["Count"] == null)
                throw new InvalidDataException("Count field missing");
            positions = new ProfilePanelPositions(root);
            var pd = new ProfileData();
            float defaultKpsY = pd.FullKpsPosition.y;
            float defaultTotalY = pd.FullTotalPosition.y;
            JsonConvert.PopulateObject(json, pd, ProfileData.ProfileSerializer);
            if (!positions.HasKpsY) pd.FullKpsPosition.y = defaultKpsY;
            if (!positions.HasTotalY) pd.FullTotalPosition.y = defaultTotalY;
            pd.SyncArraysFromLists(warn);
            if (pd.Count == null || pd.Count.Length > MaxKeySlots)
                throw new InvalidDataException($"Invalid Count length: {pd.Count?.Length.ToString() ?? "null"}");
            if (pd.Count.Length != MaxKeySlots)
            {
                var counts = new int[MaxKeySlots];
                Array.Copy(pd.Count, counts, pd.Count.Length);
                pd.Count = counts;
            }
            return pd;
        }

        private static bool ProfileMigrationNeedsChoice(ProfileData pd, ProfilePanelPositions positions)
            => pd.DataVersion <= 0 && (positions.HasFields
                || (pd.KeyViewerStyle != KeyviewerStyle.Key24
                    && pd.FootKeyViewerStyle != FootKeyviewerStyle.None));

        private static void RequireProfileMigrationOrigin(ProfileData pd, ProfilePanelPositions positions)
        {
            // Meta=6 is shared by old imports and files rewritten by 1.7.2. Neither coordinates
            // nor zero counts distinguish them. Only an exact sidecar match may restore a stamp.
            // meta、坐标和零计数都不能证明文件来源，边车必须精确匹配原文件指纹。
            if (ProfileMigrationNeedsChoice(pd, positions))
                throw new ProfileMigrationChoiceRequiredException();
        }

        private static void MigrateInactiveProfile(string name, string path, ProfileData pd, ProfilePanelPositions positions)
        {
            // Leave this file unstamped and untouched. Selecting it later rechecks the original
            // bytes and offers a copy; a healthy active profile does not need to wait for that.
            if (ProfileMigrationNeedsChoice(pd, positions))
            {
                Loader.Warning($"KeyViewer: deferred migration of '{name}'; select the profile to choose how to recover a copy.");
                return;
            }

            ApplyProfileValueMigrations(pd, positions);
            pd.SyncListsToArrays();
            WriteAllTextSafe(path, JsonConvert.SerializeObject(pd, Formatting.Indented, ProfileData.ProfileSerializer));
            WriteMigrationStamp(name, pd);
        }

        private static void ApplyProfileValueMigrations(ProfileData pd, ProfilePanelPositions positions)
        {
            MigrateFootSlots(pd);
            if (pd.DataVersion >= 6) return;
            FlipStoredPanelY(pd, positions);
            // A later write will materialize missing panel positions using current defaults.
            // Seal that decision before any intermediate save can mislabel the defaults as v5.
            // 保存会补上缺失的新版默认坐标，先盖戳，避免中途重启把默认值当成 v5 数据。
            pd.DataVersion = 6;
        }

        private static void FlipStoredPanelY(ProfileData pd, ProfilePanelPositions positions)
        {
            if (positions.HasKpsY) pd.FullKpsPosition = FlipYConvention(pd.FullKpsPosition);
            if (positions.HasTotalY) pd.FullTotalPosition = FlipYConvention(pd.FullTotalPosition);
        }

        private static void ApplyProfileMigrationChoice(ProfileData pd, ProfilePanelPositions positions,
            ProfileMigrationChoice choice)
        {
            // Foot slots and panel coordinates are independent migrations.
            if ((choice & ProfileMigrationChoice.LegacyFootSlots) != 0) MigrateFootSlots(pd);
            else pd.FootSlotsMigrationDeferred = false;
            if ((choice & ProfileMigrationChoice.LegacyPanelY) != 0) FlipStoredPanelY(pd, positions);
            pd.DataVersion = Math.Max(pd.DataVersion, KeyViewerSettings.CurrentVersion);
        }

        private void QueueProfileMigrationChoice(string name)
        {
            pendingPackageMigration = null;
            pendingMigrationProfile = name;
            migrationCopyChoice = ProfileMigrationChoice.KeepExisting;
        }

        // Read the source afresh, never the temporary startup layout. This method writes only a
        // unique copy; activation owns any later metadata/sidecar writes. / 只生成新副本，不覆盖原件。
        private string CreateProfileMigrationCopy(ProfileMigrationChoice choice)
        {
            if ((choice & ~(ProfileMigrationChoice.LegacyFootSlots | ProfileMigrationChoice.LegacyPanelY)) != 0)
                throw new ArgumentOutOfRangeException(nameof(choice));
            if (metadataLoadError != null) throw new IOException(metadataLoadError);
            string source = pendingMigrationProfile;
            if (string.IsNullOrWhiteSpace(source))
                throw new InvalidOperationException("No profile is awaiting a migration choice");
            string json = File.ReadAllText(GetProfilePath(source));
            ProfileData pd = ReadProfileDocumentCore(json, out ProfilePanelPositions positions, Loader.Warning);
            RestoreMigrationStampsFromSidecar(source, pd);
            if (ProfileMigrationNeedsChoice(pd, positions))
                ApplyProfileMigrationChoice(pd, positions, choice);
            else
                ApplyProfileValueMigrations(pd, positions);
            pd.NodeDefaultsVersion = Math.Max(pd.NodeDefaultsVersion, ProfileData.NodeTextDefaultsVersion);
            pd.SyncListsToArrays();
            string name = MakeUniqueProfileName(source + (choice == ProfileMigrationChoice.KeepExisting
                ? " - preserved" : " - migrated"));
            WriteProfileText(GetProfilePath(name), JsonConvert.SerializeObject(pd, ProfileData.ProfileSerializer),
                replaceExisting: false);
            return name;
        }

        private void DismissProfileMigrationChoice()
        {
            pendingPackageMigration = null;
            pendingMigrationProfile = null;
        }

        private void ResolveProfileMigration(ProfileMigrationChoice choice)
        {
            if (pendingPackageMigration != null)
            {
                ResumePackageMigration(choice);
                return;
            }
            string copy = null;
            try
            {
                copy = CreateProfileMigrationCopy(choice);
                ActivateImportedProfile(copy);
                pendingMigrationProfile = null;
                lastSaveError = null;
            }
            catch (Exception e)
            {
                lastSaveError = (copy == null ? "" : string.Format(I18n.Tr("profile_migration_copy_saved"), copy) + " ")
                    + e.Message;
                Loader.Error("KeyViewer: migration copy could not be activated: " + lastSaveError);
            }
        }
    }
}
