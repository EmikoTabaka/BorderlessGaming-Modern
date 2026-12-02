// Copyright (c) 2026 EmikoTabaka
// Part of Borderless Gaming Modern (.NET 8 x64 fork) — Licensed under GNU GPLv2.
using BorderlessGaming.Logic.Steam;
using Xunit;

namespace BorderlessGaming.Tests
{
    public class VdfParserTests
    {
        [Fact]
        public void Parse_NestedModernAndLegacyLibraryFolders_ExtractsAllPathsAndApps()
        {
            string sampleVdf = @"
// Auto-generated Valve KeyValues file
""libraryfolders""
{
    ""0""
    {
        ""path"" ""C:\\Program Files (x86)\\Steam""
        ""label"" """"
        ""apps""
        {
            ""228200"" ""123456""
            ""228980"" ""999""
        }
    }
    ""1"" ""D:\\SteamLibrary""
}";
            VdfNode root = VdfParser.Parse(sampleVdf);
            Assert.NotNull(root);
            Assert.True(root.Children.ContainsKey("libraryfolders"));

            VdfNode folders = root.GetSection("libraryfolders");
            Assert.NotNull(folders);
            Assert.Equal(@"C:\Program Files (x86)\Steam", folders.GetSection("0")?.GetString("path"));
            Assert.Equal(@"D:\SteamLibrary", folders.GetString("1"));
            Assert.Equal("123456", folders.GetSection("0")?.GetSection("apps")?.GetString("228200"));
        }

        [Fact]
        public void Parse_EscapedQuotesAndTabs_UnescapesProperly()
        {
            string vdf = @"
""AppState""
{
    ""appid"" ""1150690""
    ""name"" ""Game \""Quoted\""\tEdition""
    ""installdir"" ""Sub\\Dir""
}";
            VdfNode root = VdfParser.Parse(vdf);
            VdfNode app = root.GetSection("AppState");
            Assert.NotNull(app);
            Assert.Equal(1150690, app.GetInt("appid"));
            Assert.Equal("Game \"Quoted\"\tEdition", app.GetString("name"));
            Assert.Equal(@"Sub\Dir", app.GetString("installdir"));
        }

        [Fact]
        public void Parse_MalformedOrTruncatedVdf_DoesNotThrowAndRecoversPartialNodes()
        {
            Assert.Empty(VdfParser.Parse(null).Children);
            Assert.Empty(VdfParser.Parse("   \r\n // only comments \r\n").Children);

            string truncated = @"""libraryfolders"" { ""0"" { ""path"" ""E:\\Games"" ";
            VdfNode partial = VdfParser.Parse(truncated);
            Assert.NotNull(partial);
            Assert.Equal(@"E:\Games", partial.GetSection("libraryfolders")?.GetSection("0")?.GetString("path"));
        }
    }
}
