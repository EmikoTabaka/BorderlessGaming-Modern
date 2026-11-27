// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;
using BorderlessGaming.Logic.Models;

namespace BorderlessGaming.Logic.Serialization
{
    public enum ProfileConflictResolution
    {
        Overwrite,
        KeepBoth,
        Skip
    }

    public sealed class ProfileMergeResult
    {
        public int AddedCount { get; set; }
        public int OverwrittenCount { get; set; }
        public int KeptBothCount { get; set; }
        public int SkippedCount { get; set; }
        public int TotalApplied => AddedCount + OverwrittenCount + KeptBothCount;
        public List<string> Conflicts { get; set; } = new List<string>();
    }

    public sealed class ProfileImportResult
    {
        public bool Success { get; set; }
        public int SchemaVersion { get; set; }
        public List<Favorite> Profiles { get; set; } = new List<Favorite>();
        public List<string> Errors { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public interface IProfileSerializationService
    {
        string ExportSingleProfile(Favorite favorite);
        string ExportProfileBundle(IEnumerable<Favorite> favorites);
        void ExportSingleProfileToFile(Favorite favorite, string filePath);
        void ExportProfileBundleToFile(IEnumerable<Favorite> favorites, string filePath);
        ProfileImportResult ImportFromJson(string json);
        ProfileImportResult ImportFromFile(string filePath);
        ProfileMergeResult MergeImportedProfiles(
            IList<Favorite> existingProfiles,
            IEnumerable<Favorite> importedProfiles,
            ProfileConflictResolution resolution = ProfileConflictResolution.Overwrite);
    }
}
