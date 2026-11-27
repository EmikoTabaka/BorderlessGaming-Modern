// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System.ComponentModel;

namespace BorderlessGaming.Logic.Models
{
    public class AppSettings
    {
        public bool SlowWindowDetection { get; set; }

        public bool ViewAllProcessDetails { get; set; }

        public bool RunOnStartup { get; set; }

        public bool StartMinimized { get; set; }

        public bool HideBalloonTips { get; set; }

        public bool CloseToTray { get; set; }

        [DefaultValue(true)]
        public bool CheckForUpdates { get; set; } = true;

        [DefaultValue("en-US")]
        public string DefaultCulture { get; set; } = "en-US";

    }
}