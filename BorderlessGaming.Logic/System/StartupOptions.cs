// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;

namespace BorderlessGaming.Logic.System
{
    public class StartupOptions
    {
        public bool Minimize { get; set; }
        public bool Silent { get; set; }
        public bool Restart { get; set; }

        public static StartupOptions Parse(string[] args)
        {
            var options = new StartupOptions();
            if (args == null)
            {
                return options;
            }

            foreach (string raw in args)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string arg = raw.Trim();
                if (string.Equals(arg, "-m", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "--minimize", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/m", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/minimize", StringComparison.OrdinalIgnoreCase))
                {
                    options.Minimize = true;
                }
                else if (string.Equals(arg, "-s", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "/s", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "/silent", StringComparison.OrdinalIgnoreCase))
                {
                    options.Silent = true;
                }
                else if (string.Equals(arg, "--restart", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "/restart", StringComparison.OrdinalIgnoreCase))
                {
                    options.Restart = true;
                }
            }

            return options;
        }
    }
}
