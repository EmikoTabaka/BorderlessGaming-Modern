// Copyright (c) AndrewMD5; Modified in 2026 by EmikoTabaka — Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace BorderlessGaming.Logic.System.Utilities
{
    public static class TaskUtilities
    {
        private const int DefaultTimeoutSeconds = 10;

        public static Task StartTaskAndWait(Action target)
        {
            return StartTaskAndWait(target, 0);
        }

        public static async Task WaitAndStartTaskAsync(
            Action target,
            int iHowLongToWait,
            CancellationToken cancellationToken = default)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (iHowLongToWait > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(iHowLongToWait), cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(target, cancellationToken).ConfigureAwait(false);
        }

        public static async Task StartTaskAndWait(Action target, int iHowLongToWait)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            int timeoutSeconds = iHowLongToWait > 0 ? iHowLongToWait : DefaultTimeoutSeconds;
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                Task workTask = Task.Run(target, cts.Token);
                Task delayTask = Task.Delay(Timeout.InfiniteTimeSpan, cts.Token);

                Task completed = await Task.WhenAny(workTask, delayTask).ConfigureAwait(false);
                if (completed == workTask)
                {
                    cts.Cancel();
                    try
                    {
                        await workTask.ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError($"TaskUtilities.StartTaskAndWait task faulted: {ex}");
                        throw;
                    }
                    return;
                }

                // Observe any late fault on workTask if it outlives the timeout.
                _ = workTask.ContinueWith(
                    t => Trace.TraceError($"TaskUtilities.StartTaskAndWait background fault after timeout: {t.Exception}"),
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                var timeoutEx = new TimeoutException($"Task timed out after {timeoutSeconds} seconds.");
                Trace.TraceWarning($"TaskUtilities.StartTaskAndWait: {timeoutEx.Message}");
                throw timeoutEx;
            }
        }
    }
}
