// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Windows.Forms;
using BorderlessGaming.Forms;
using BorderlessGaming.Logic.System;
using BorderlessGaming.Logic.Windows;

namespace BorderlessGaming
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            StartupOptions startupOptions = StartupOptions.Parse(args);
            TimeSpan acquireTimeout = startupOptions.Restart
                ? TimeSpan.FromSeconds(5)
                : TimeSpan.Zero;

            using (var singleInstance = new SingleInstanceService())
            {
                if (!singleInstance.TryAcquire(acquireTimeout))
                {
                    if (!startupOptions.Silent)
                    {
                        singleInstance.NotifyExistingInstance();
                    }

                    return;
                }

                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                CursorClipService.RegisterProcessFailSafe();

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Tools.Setup();
                Application.Run(new MainWindow(singleInstance));
            }
        }
    }
}
