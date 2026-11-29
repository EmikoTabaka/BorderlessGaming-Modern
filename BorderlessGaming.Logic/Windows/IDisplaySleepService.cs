// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;

namespace BorderlessGaming.Logic.Windows
{
    [Flags]
    public enum ExecutionState : uint
    {
        ES_SYSTEM_REQUIRED = 0x00000001u,
        ES_DISPLAY_REQUIRED = 0x00000002u,
        ES_CONTINUOUS = 0x80000000u
    }

    public interface IDisplaySleepService : IDisposable
    {
        bool IsPreventingSleep { get; }
        bool IsPaused { get; set; }

        void RegisterTarget(IntPtr hwnd);
        void UnregisterTarget(IntPtr hwnd);
        void UnregisterAllTargets();
        void ReevaluateFocus(IntPtr foregroundHwnd);
        void ResetExecutionState();
    }
}
