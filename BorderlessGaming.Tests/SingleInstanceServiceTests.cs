// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using System;
using System.Threading;
using BorderlessGaming.Logic.System;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class SingleInstanceServiceTests
    {
        private static (string MutexName, string MessageName) CreateIsolatedNames()
        {
            string suffix = Guid.NewGuid().ToString("N");
            return (
                $@"Local\BG_SingleInstanceTest_{suffix}",
                $"BG_ShowWindowTest_{suffix}");
        }

        [Fact]
        public void TryAcquire_FirstInstanceSucceeds_SecondInstanceFailsImmediately()
        {
            (string mutexName, string msgName) = CreateIsolatedNames();

            using var first = new SingleInstanceService(mutexName, msgName);
            using var second = new SingleInstanceService(mutexName, msgName);

            Assert.True(first.TryAcquire(TimeSpan.Zero));
            Assert.True(first.IsPrimaryInstance);

            bool secondAcquired = true;
            var contender = new Thread(() =>
            {
                secondAcquired = second.TryAcquire(TimeSpan.Zero);
            })
            {
                IsBackground = true
            };
            contender.Start();
            Assert.True(contender.Join(TimeSpan.FromSeconds(2)));

            Assert.False(secondAcquired);
            Assert.False(second.IsPrimaryInstance);
        }

        [Fact]
        public void TryAcquire_AfterReleaseOrDispose_SecondInstanceSucceeds()
        {
            (string mutexName, string msgName) = CreateIsolatedNames();

            var first = new SingleInstanceService(mutexName, msgName);
            Assert.True(first.TryAcquire(TimeSpan.Zero));

            first.Release();
            Assert.False(first.IsPrimaryInstance);
            first.Release(); // Idempotent
            first.Dispose();

            using var second = new SingleInstanceService(mutexName, msgName);
            Assert.True(second.TryAcquire(TimeSpan.Zero));
            Assert.True(second.IsPrimaryInstance);
        }

        [Fact]
        public void TryAcquire_WithTimeout_SucceedsWhenFirstInstanceReleasesForRestart()
        {
            (string mutexName, string msgName) = CreateIsolatedNames();

            using var first = new SingleInstanceService(mutexName, msgName);
            using var acquiredGate = new ManualResetEventSlim(false);
            Exception threadEx = null;

            var ownerThread = new Thread(() =>
            {
                try
                {
                    if (!first.TryAcquire(TimeSpan.Zero))
                    {
                        throw new InvalidOperationException("Initial owner failed to acquire mutex.");
                    }

                    acquiredGate.Set();
                    Thread.Sleep(120);
                    first.Release();
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                    acquiredGate.Set();
                }
            })
            {
                IsBackground = true
            };
            ownerThread.Start();

            Assert.True(acquiredGate.Wait(TimeSpan.FromSeconds(2)));
            Assert.Null(threadEx);

            using var second = new SingleInstanceService(mutexName, msgName);
            Assert.True(second.TryAcquire(TimeSpan.FromSeconds(3)));
            Assert.True(second.IsPrimaryInstance);

            ownerThread.Join(TimeSpan.FromSeconds(2));
        }

        [Fact]
        public void TryAcquire_RecoversCleanlyFromAbandonedMutex()
        {
            (string mutexName, string msgName) = CreateIsolatedNames();

            var crashedInstance = new SingleInstanceService(mutexName, msgName);
            bool threadAcquired = false;

            var dyingThread = new Thread(() =>
            {
                threadAcquired = crashedInstance.TryAcquire(TimeSpan.Zero);
                // Exit thread intentionally without calling Release() to simulate abrupt process termination.
            })
            {
                IsBackground = true
            };
            dyingThread.Start();
            Assert.True(dyingThread.Join(TimeSpan.FromSeconds(3)));
            Assert.True(threadAcquired);

            try
            {
                using var recovered = new SingleInstanceService(mutexName, msgName);
                Assert.True(recovered.TryAcquire(TimeSpan.FromSeconds(1)));
                Assert.True(recovered.IsPrimaryInstance);
            }
            finally
            {
                crashedInstance.Dispose();
            }
        }

        [Fact]
        public void StartupOptions_Parse_HandlesRestartMinimizeSilentAndBuildRestartArgs()
        {
            StartupOptions parsed = StartupOptions.Parse(new[] { "--RESTART", "-m", "/silent" });
            Assert.True(parsed.Restart);
            Assert.True(parsed.Minimize);
            Assert.True(parsed.Silent);

            Assert.Equal("--restart", SingleInstanceService.BuildRestartArguments(null));
            Assert.Equal("--restart", SingleInstanceService.BuildRestartArguments(new[] { "BorderlessGaming.exe", "--minimize" }));
            Assert.Equal("--restart --portable", SingleInstanceService.BuildRestartArguments(new[] { "BorderlessGaming.exe", "--portable" }));
            Assert.Equal("--restart --portable", SingleInstanceService.BuildRestartArguments(new[] { "-p" }));
        }

        [Fact]
        public void ActivateMessageId_IsRegisteredNonZero()
        {
            (string mutexName, string msgName) = CreateIsolatedNames();
            using var service = new SingleInstanceService(mutexName, msgName);
            Assert.NotEqual(0u, service.ActivateMessageId);
        }
    }
}
