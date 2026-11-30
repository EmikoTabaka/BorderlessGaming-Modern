// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;

namespace BorderlessGaming.Logic.Steam
{
    public sealed class SteamExecutableCandidate
    {
        public string Path { get; set; }
        public string FileName { get; set; }
        public long FileSizeBytes { get; set; }
        public bool HasEmbeddedIcon { get; set; }
        public int Score { get; set; }
    }

    public sealed class SteamGameInfo
    {
        public int AppId { get; set; }
        public string Name { get; set; }
        public string InstallDir { get; set; }
        public string InstallFullPath { get; set; }
        public string LibraryPath { get; set; }
        public int StateFlags { get; set; }
        public string PrimaryExecutablePath { get; set; }
        public string PrimaryExecutableName { get; set; }
        public List<SteamExecutableCandidate> ExecutableCandidates { get; set; } = new List<SteamExecutableCandidate>();
        public string IconDataUrl { get; set; }
        public string HeaderDataUrl { get; set; }
    }
}
