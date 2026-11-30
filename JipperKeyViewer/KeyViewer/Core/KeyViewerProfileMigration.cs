using System;
using System.IO;
using Newtonsoft.Json;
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

        private static ProfileData ReadProfileDocument(string json)
        {
            // Count must belong to the root; a nested FmNode.Count cannot validate the document.
            if (!HasRootProperty(json, "Count"))
                throw new InvalidDataException("Count field missing");
            var pd = new ProfileData();
            JsonConvert.PopulateObject(json, pd, ProfileData.ProfileSerializer);
            pd.SyncArraysFromLists();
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

        private static bool ProfileMigrationNeedsChoice(ProfileData pd, bool hasFullKpsPosition)
            => pd.DataVersion <= 0 && (hasFullKpsPosition
                || (pd.KeyViewerStyle != KeyviewerStyle.Key24
                    && pd.FootKeyViewerStyle != FootKeyviewerStyle.None));

        private static void RequireProfileMigrationOrigin(ProfileData pd, bool hasFullKpsPosition)
        {
            // Meta=6 is shared by old imports and files rewritten by 1.7.2. Neither coordinates
            // nor zero counts distinguish them. Only an exact sidecar match may restore a stamp.
            // meta、坐标和零计数都不能证明文件来源，边车必须精确匹配原文件指纹。
            if (ProfileMigrationNeedsChoice(pd, hasFullKpsPosition))
                throw new ProfileMigrationChoiceRequiredException();
        }

        private static void ApplyProfileValueMigrations(ProfileData pd, bool hasFullKpsPosition)
        {
            MigrateFootSlots(pd);
            if (pd.DataVersion < 6 && hasFullKpsPosition)
            {
                pd.FullKpsPosition = FlipYConvention(pd.FullKpsPosition);
                pd.FullTotalPosition = FlipYConvention(pd.FullTotalPosition);
                pd.DataVersion = 6;
            }
        }

        private void QueueProfileMigrationChoice(string name)
        {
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
            ProfileData pd = ReadProfileDocument(json);
            bool hasPositions = HasRootProperty(json, "FullKpsPosition");
            RestoreMigrationStampsFromSidecar(source, pd);
            if (!ProfileMigrationNeedsChoice(pd, hasPositions))
                ApplyProfileValueMigrations(pd, hasPositions);
            else
            {
                // v4 slots + v5 Y is a valid combination. Never couple the two choices.
                // v4 槽位与 v5 Y 约定可以同时存在，两项必须分别选择。
                if ((choice & ProfileMigrationChoice.LegacyFootSlots) != 0)
                    MigrateFootSlots(pd);
                else
                    pd.FootSlotsMigrationDeferred = false;
                if (hasPositions && (choice & ProfileMigrationChoice.LegacyPanelY) != 0)
                {
                    pd.FullKpsPosition = FlipYConvention(pd.FullKpsPosition);
                    pd.FullTotalPosition = FlipYConvention(pd.FullTotalPosition);
                }
            }
            pd.DataVersion = Math.Max(pd.DataVersion, KeyViewerSettings.CurrentVersion);
            pd.NodeDefaultsVersion = Math.Max(pd.NodeDefaultsVersion, ProfileData.NodeTextDefaultsVersion);
            pd.SyncListsToArrays();
            string name = MakeUniqueProfileName(source + (choice == ProfileMigrationChoice.KeepExisting
                ? " - preserved" : " - migrated"));
            WriteProfileText(GetProfilePath(name), JsonConvert.SerializeObject(pd, ProfileData.ProfileSerializer),
                replaceExisting: false);
            return name;
        }

        private void DismissProfileMigrationChoice() => pendingMigrationProfile = null;

        private void ResolveProfileMigration(ProfileMigrationChoice choice)
        {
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
