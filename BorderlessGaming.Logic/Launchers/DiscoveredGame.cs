// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.Collections.Generic;
using BorderlessGaming.Logic.Steam;

namespace BorderlessGaming.Logic.Launchers
{
    public sealed class DiscoveredGame
    {
        public string Title { get; set; } = string.Empty;
        public GameLauncher Launcher { get; set; }
        public string AppId { get; set; } = string.Empty;
        public string InstallDirectory { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public List<string> AlternativeExecutables { get; set; } = new List<string>();
        public List<SteamExecutableCandidate> ExecutableCandidates { get; set; } = new List<SteamExecutableCandidate>();
        public byte[] IconBytes { get; set; }
    }
}
