// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using BorderlessGaming.Logic.Localization;

namespace BorderlessGaming.Services
{
    internal static class NativeStrings
    {
        private static LanguageCatalogService _catalog = new LanguageCatalogService();

        public static void Configure(LanguageCatalogService catalog)
        {
            if (catalog != null)
            {
                _catalog = catalog;
            }
        }

        public static bool IsPolish(string lang)
        {
            return string.Equals(lang?.Trim(), "pl", global::System.StringComparison.OrdinalIgnoreCase);
        }

        private static string Resolve(string lang, string key, string enFallback, string plFallback)
        {
            string fallback = IsPolish(lang) ? plFallback : enFallback;
            return _catalog.GetString(lang, key, fallback);
        }

        public static string UnknownBridgeAction(string lang, string action) =>
            Resolve(
                lang,
                "native.unknownBridgeAction",
                "Unknown bridge action: {action}",
                "Nieznana akcja mostu: {action}")
            .Replace("{action}", action ?? string.Empty);

        public static string TrayOpen(string lang) =>
            Resolve(lang, "native.trayOpen", "Open", "Otwórz");

        public static string TrayPauseAutomation(string lang) =>
            Resolve(lang, "native.trayPauseAutomation", "Pause Automation", "Wstrzymaj automatyzację");

        public static string TrayScanSteam(string lang) =>
            Resolve(lang, "native.trayScanSteam", "Scan Installed Games", "Skanuj zainstalowane gry");

        public static string TrayExit(string lang) =>
            Resolve(lang, "native.trayExit", "Exit", "Zakończ");

        public static string TrayMinimizedFormat(string lang) =>
            Resolve(lang, "native.trayMinimizedFormat", "{0} is minimized to the system tray.", "{0} został zminimalizowany do zasobnika.");

        public static string MonitorPrimaryTag(string lang) =>
            Resolve(lang, "native.monitorPrimaryTag", " (Primary)", " (Główny)");

        public static string MonitorSuperSizeLabel(string lang) =>
            Resolve(lang, "native.monitorSuperSizeLabel", "SuperSize (All Displays)", "SuperSize (Wszystkie ekrany)");

        public static string ImportDialogTitle(string lang) =>
            Resolve(lang, "native.importDialogTitle", "Import Borderless Gaming Modern Profiles", "Importuj profile Borderless Gaming Modern");

        public static string ImportDialogFilter(string lang) =>
            Resolve(
                lang,
                "native.importDialogFilter",
                "Borderless Gaming Modern Profile (*.json)|*.json|All files (*.*)|*.*",
                "Profil Borderless Gaming Modern (*.json)|*.json|Wszystkie pliki (*.*)|*.*");

        public static string ExportSingleDialogTitle(string lang) =>
            Resolve(lang, "native.exportSingleDialogTitle", "Export Borderless Gaming Modern Profile", "Eksportuj profil Borderless Gaming Modern");

        public static string ExportSingleDialogFilter(string lang) =>
            Resolve(
                lang,
                "native.exportSingleDialogFilter",
                "Borderless Gaming Modern Profile (*.json)|*.json",
                "Profil Borderless Gaming Modern (*.json)|*.json");

        public static string ExportAllDialogTitle(string lang) =>
            Resolve(lang, "native.exportAllDialogTitle", "Export All Borderless Gaming Modern Profiles", "Eksportuj wszystkie profile Borderless Gaming Modern");

        public static string ExportAllDialogFilter(string lang) =>
            Resolve(
                lang,
                "native.exportAllDialogFilter",
                "Borderless Gaming Modern Profile Bundle (*.json)|*.json",
                "Pakiet profili Borderless Gaming Modern (*.json)|*.json");

        public static string AreaSelectorWindowTitle(string lang) =>
            Resolve(lang, "native.areaSelectorWindowTitle", "Select Screen Area", "Wybór obszaru ekranu");

        public static string AreaSelectorInstruction(string lang) =>
            Resolve(
                lang,
                "native.areaSelectorInstruction",
                "Drag to select screen area • Drag inside to move • Enter / double-click = confirm • Esc / right-click = cancel",
                "Przeciągnij, aby zaznaczyć obszar • Przesuń wewnątrz • Enter / dwuklik = zatwierdź • Esc / PPM = anuluj");
    }
}
