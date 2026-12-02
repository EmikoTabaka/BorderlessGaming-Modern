// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using BorderlessGaming.Logic.Models;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class FavoriteMatchingTests
    {
        [Theory]
        [InlineData("RelicCOH", "RelicCOH", true)]
        [InlineData("RelicCOH", "reliccoh", true)]
        [InlineData("RelicCOH.exe", "RelicCOH", true)]
        [InlineData("RelicCOH", "RelicCOH.exe", true)]
        [InlineData("RelicCOH", "OtherGame", false)]
        [InlineData("RelicCOH", "", false)]
        public void Matches_ProcessMode_IsCaseInsensitiveAndExeNormalized(string searchText, string binaryName, bool expected)
        {
            var fav = new Favorite
            {
                Type = FavoriteType.Process,
                SearchText = searchText
            };

            Assert.Equal(expected, fav.Matches(binaryName, "Any Window Title"));
        }

        [Theory]
        [InlineData("Rise of the Tomb Raider", "Rise of the Tomb Raider", true)]
        [InlineData("Rise of the Tomb Raider", "rise of the tomb raider", true)]
        [InlineData("Rise of the Tomb Raider", "Rise of the Tomb Raider v1.0", false)]
        public void Matches_TitleMode_ComparesCaseInsensitively(string searchText, string title, bool expected)
        {
            var fav = new Favorite
            {
                Type = FavoriteType.Title,
                SearchText = searchText
            };

            Assert.Equal(expected, fav.Matches("ROTTR", title));
        }

        [Fact]
        public void Matches_RegexMode_EvaluatesPatternAndHandlesInvalidRegexSafely()
        {
            var valid = new Favorite
            {
                Type = FavoriteType.Regex,
                SearchText = @"^Rise of the Tomb Raider v\d+\.\d+"
            };
            Assert.True(valid.Matches("ROTTR", "Rise of the Tomb Raider v1.0 build 820"));
            Assert.False(valid.Matches("ROTTR", "Unrelated Game"));

            var broken = new Favorite
            {
                Type = FavoriteType.Regex,
                SearchText = "[unclosed-bracket("
            };
            Assert.False(broken.Matches("ROTTR", "Any Title"));
        }

        [Fact]
        public void Matches_NullProcessDetails_ReturnsFalseSafely()
        {
            var fav = new Favorite { Type = FavoriteType.Process, SearchText = "Game" };
            Assert.False(fav.Matches(null));
        }
    }
}
