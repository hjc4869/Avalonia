#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.UnitTests;
using SkiaSharp;
using Xunit;
using static Avalonia.Media.Fonts.Tables.OS2Table;

namespace Avalonia.Skia.UnitTests.Media
{
    public class FontManagerImplTests
    {
        private const FontSelectionFlags Regular = FontSelectionFlags.REGULAR;

        [Fact]
        public void Should_Report_A_Platform_Bold_For_A_Static_Regular_Face_Reported_Bold()
        {
            Assert.Equal(FontSimulations.Bold, FontManagerImpl.GetPlatformSimulations(700, SKFontStyleSlant.Upright,
                400, Regular, isVariable: false, hasSlantAxis: false));
        }

        [Fact]
        public void Should_Report_A_Platform_Oblique_For_A_Static_Upright_Face_Reported_Slanted()
        {
            Assert.Equal(FontSimulations.Oblique, FontManagerImpl.GetPlatformSimulations(400,
                SKFontStyleSlant.Oblique, 400, Regular, isVariable: false, hasSlantAxis: false));
        }

        [Theory]
        [InlineData(700, 700, (int)FontSelectionFlags.BOLD)]
        [InlineData(700, 7, (int)FontSelectionFlags.REGULAR)]
        [InlineData(600, 600, (int)FontSelectionFlags.REGULAR)]
        public void Should_Not_Report_A_Platform_Bold_For_A_Static_Face_Designed_Bold(int reportedWeight,
            int weightClass, int fsSelection)
        {
            Assert.Equal(FontSimulations.None, FontManagerImpl.GetPlatformSimulations(reportedWeight,
                SKFontStyleSlant.Upright, weightClass, (FontSelectionFlags)fsSelection, isVariable: false, hasSlantAxis: false));
        }

        [Theory]
        [InlineData(SKFontStyleSlant.Italic, (int)FontSelectionFlags.ITALIC)]
        [InlineData(SKFontStyleSlant.Oblique, (int)FontSelectionFlags.OBLIQUE)]
        public void Should_Not_Report_A_Platform_Oblique_For_A_Static_Face_Designed_Slanted(SKFontStyleSlant slant,
            int fsSelection)
        {
            Assert.Equal(FontSimulations.None, FontManagerImpl.GetPlatformSimulations(400, slant, 400, (FontSelectionFlags)fsSelection,
                isVariable: false, hasSlantAxis: false));
        }

        [Theory]
        [InlineData(600)]
        [InlineData(700)]
        [InlineData(900)]
        public void Should_Not_Report_A_Platform_Bold_For_A_Variable_Face_Instance(int reportedWeight)
        {
            // The OS/2 table of a variable font describes its default instance only.
            Assert.Equal(FontSimulations.None, FontManagerImpl.GetPlatformSimulations(reportedWeight,
                SKFontStyleSlant.Upright, 400, Regular, isVariable: true, hasSlantAxis: false));
        }

        [Fact]
        public void Should_Report_A_Platform_Oblique_For_A_Variable_Face_Without_A_Slant_Axis()
        {
            Assert.Equal(FontSimulations.Oblique, FontManagerImpl.GetPlatformSimulations(700,
                SKFontStyleSlant.Oblique, 400, Regular, isVariable: true, hasSlantAxis: false));
        }

        [Theory]
        [InlineData(SKFontStyleSlant.Italic)]
        [InlineData(SKFontStyleSlant.Oblique)]
        public void Should_Not_Report_A_Platform_Oblique_For_A_Variable_Face_With_A_Slant_Axis(
            SKFontStyleSlant slant)
        {
            Assert.Equal(FontSimulations.None, FontManagerImpl.GetPlatformSimulations(400, slant, 400, Regular,
                isVariable: true, hasSlantAxis: true));
        }

        [Theory]
        [InlineData(FontSimulations.Bold, (int)SKFontStyleWeight.Normal)]
        [InlineData(FontSimulations.Oblique, (int)SKFontStyleWeight.Bold)]
        [InlineData(FontSimulations.Bold | FontSimulations.Oblique, (int)SKFontStyleWeight.Normal)]
        public void Should_Request_The_Designed_Face_Of_A_Typeface_The_Platform_Simulated(
            FontSimulations platformSimulations, int expectedWeight)
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                using var matched = LoadTypeface(ArefBoldUri);

                Assert.True(FontManagerImpl.TryGetDesignedFaceStyle(matched, platformSimulations,
                    out var designedStyle));

                // A weight the platform did not simulate is the face's own and is requested again.
                Assert.Equal(expectedWeight, designedStyle.Weight);
                Assert.Equal(SKFontStyleSlant.Upright, designedStyle.Slant);
                Assert.Equal(matched.FontWidth, designedStyle.Width);
            }
        }

        [Fact]
        public void Should_Not_Request_Another_Face_For_A_Typeface_The_Platform_Did_Not_Simulate()
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                using var matched = LoadTypeface(ArefBoldUri);

                Assert.False(FontManagerImpl.TryGetDesignedFaceStyle(matched, FontSimulations.None, out _));
            }
        }

        [Theory]
        [InlineData(FontStyle.Normal)]
        [InlineData(FontStyle.Italic)]
        public void Should_Keep_The_Designed_Bold_Face_Of_A_Colour_Font_Family(FontStyle style)
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                var bold = LoadTypeface(ArefBoldUri);

                using var typeface = FontManagerImpl.CreatePlatformTypeface(bold, style, FontWeight.Bold,
                    FontStretch.Normal);

                Assert.Same(bold, typeface.SKTypeface);
                Assert.Equal(FontWeight.Bold, typeface.Weight);
                Assert.Equal(FontSimulations.None, typeface.FontSimulations & FontSimulations.Bold);
            }
        }

        [Theory]
        [InlineData(FontStyle.Normal, 700, FontSimulations.Bold)]
        [InlineData(FontStyle.Italic, 400, FontSimulations.Oblique)]
        [InlineData(FontStyle.Italic, 700, FontSimulations.Bold | FontSimulations.Oblique)]
        public void Should_Simulate_A_Colour_Font_Face_Matched_To_A_Bold_Or_Slanted_Request(FontStyle style,
            int weight, FontSimulations expectedSimulations)
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                var regular = LoadTypeface(ArefRegularUri);

                using var typeface = FontManagerImpl.CreatePlatformTypeface(regular, style, (FontWeight)weight,
                    FontStretch.Normal);

                Assert.Same(regular, typeface.SKTypeface);
                Assert.Equal(expectedSimulations, typeface.FontSimulations);
                Assert.Equal((FontWeight)weight, typeface.Weight);
                Assert.Equal(style, typeface.Style);
            }
        }

        [Theory]
        [InlineData(FontSimulations.Bold)]
        [InlineData(FontSimulations.Oblique)]
        [InlineData(FontSimulations.Bold | FontSimulations.Oblique)]
        public void Should_Simulate_A_Colour_Font_Face_Created_From_A_Stream(FontSimulations simulations)
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                var assetLoader = AvaloniaLocator.Current.GetRequiredService<IAssetLoader>();

                using var stream = assetLoader.Open(new Uri(ArefRegularUri, UriKind.Absolute));

                Assert.True(new FontManagerImpl().TryCreateGlyphTypeface(stream, simulations, out var typeface));

                using (typeface)
                {
                    Assert.Equal(simulations, typeface.FontSimulations);
                }
            }
        }

        [LinuxFact("Only FreeType loads a Type 1 font from a stream.")]
        public void Should_Wrap_A_Face_Without_A_Table_Directory()
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                var type1 = LoadTypeface(Type1Uri);

                Assert.Equal(0, type1.TableCount);
                Assert.False(SkiaTypeface.IsColorFont(type1));

                using var typeface = FontManagerImpl.CreatePlatformTypeface(type1, FontStyle.Italic,
                    FontWeight.Bold, FontStretch.Normal);

                Assert.Equal(FontSimulations.None, typeface.PlatformSimulations);
                Assert.Equal(FontSimulations.Bold | FontSimulations.Oblique, typeface.FontSimulations);
            }
        }

        [LinuxFact("Only FreeType loads a Type 1 font from a stream.")]
        public void Should_Not_Create_A_Glyph_Typeface_For_A_Face_Without_A_Table_Directory()
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                var type1 = LoadTypeface(Type1Uri);

                using var typeface = FontManagerImpl.CreatePlatformTypeface(type1, FontStyle.Normal,
                    FontWeight.Normal, FontStretch.Normal);

                // A system font collection skips the face when no glyph typeface can read its cmap.
                Assert.Null(GlyphTypeface.TryCreate(typeface));
            }
        }

        [LinuxFact("Only fontconfig matches a family request against every installed face.")]
        public void Should_Match_A_Face_Of_An_Installed_Family_When_The_Platform_Matches_Another_Family()
        {
            using (UnitTestApplication.Start(TestServices.MockPlatformRenderInterface))
            {
                // A face that names no family wins every fontconfig match and Skia drops it, but SkiaSharp
                // also hangs listing the family names of such a face. Preferring a face of another family
                // for every request leaves Skia without a match the same way.
                using var fontconfig = new FontconfigFixture([NotoMonoUri, ArefRegularUri], ArefRegularUri);
                using var skFontManager = fontconfig.CreateFontManager();

                Assert.Null(skFontManager.MatchFamily("Noto Mono", SKFontStyle.Normal));

                var fontManager = new FontManagerImpl(skFontManager);

                Assert.True(fontManager.TryCreateGlyphTypeface("Noto Mono", FontStyle.Normal, FontWeight.Normal,
                    FontStretch.Normal, out var typeface));

                var glyphTypeface = GlyphTypeface.TryCreate(typeface);

                Assert.NotNull(glyphTypeface);
                Assert.Equal("Noto Mono", glyphTypeface.FamilyName);

                // The glyph typeface owns the platform typeface.
                glyphTypeface.Dispose();

                Assert.False(fontManager.TryCreateGlyphTypeface("Consolas", FontStyle.Normal, FontWeight.Normal,
                    FontStretch.Normal, out _));
            }
        }

        /// <summary>
        /// A fontconfig configuration of its own that lists only the given fonts and prefers one of them
        /// for every request.
        /// </summary>
        private sealed class FontconfigFixture : IDisposable
        {
            private const string ConfigFileVariable = "FONTCONFIG_FILE";

            private readonly string _directory;
            private readonly string _configFile;

            public FontconfigFixture(string[] fontUris, string preferredFontUri)
            {
                _directory = Directory.CreateTempSubdirectory("avalonia-fontconfig-").FullName;

                var fontDirectory = Directory.CreateDirectory(Path.Combine(_directory, "fonts")).FullName;
                var assetLoader = AvaloniaLocator.Current.GetRequiredService<IAssetLoader>();
                var preferredFont = "";

                for (var i = 0; i < fontUris.Length; i++)
                {
                    var fontUri = fontUris[i];
                    var path = Path.Combine(fontDirectory, $"font{i}.ttf");

                    using (var source = assetLoader.Open(new Uri(fontUri, UriKind.Absolute)))
                    using (var target = File.Create(path))
                    {
                        source.CopyTo(target);
                    }

                    if (fontUri == preferredFontUri)
                    {
                        preferredFont = path;
                    }
                }

                _configFile = Path.Combine(_directory, "fonts.conf");

                File.WriteAllText(_configFile,
                    $"""
                     <?xml version="1.0"?>
                     <!DOCTYPE fontconfig SYSTEM "urn:fontconfig:fonts.dtd">
                     <fontconfig>
                       <dir>{fontDirectory}</dir>
                       <cachedir>{Path.Combine(_directory, "cache")}</cachedir>
                       <match target="pattern">
                         <edit name="file" mode="assign"><string>{preferredFont}</string></edit>
                       </match>
                     </fontconfig>
                     """);
            }

            /// <summary>
            /// Creates a font manager that loads this configuration.
            /// </summary>
            /// <remarks>
            /// fontconfig reads the configuration file from the native environment, which the managed
            /// environment does not write to.
            /// </remarks>
            public SKFontManager CreateFontManager()
            {
                var previous = Marshal.PtrToStringUTF8(getenv(ConfigFileVariable));

                setenv(ConfigFileVariable, _configFile, 1);

                try
                {
                    return SKFontManager.CreateDefault();
                }
                finally
                {
                    if (previous is null)
                    {
                        unsetenv(ConfigFileVariable);
                    }
                    else
                    {
                        setenv(ConfigFileVariable, previous, 1);
                    }
                }
            }

            public void Dispose() => Directory.Delete(_directory, recursive: true);

            [DllImport("libc")]
            private static extern IntPtr getenv(string name);

            [DllImport("libc")]
            private static extern int setenv(string name, string value, int overwrite);

            [DllImport("libc")]
            private static extern int unsetenv(string name);
        }

        private const string Type1Uri =
            "resm:Avalonia.Skia.UnitTests.Fonts.AvaloniaType1Test.pfa?assembly=Avalonia.Skia.UnitTests";

        private const string ArefRegularUri =
            "resm:Avalonia.Skia.UnitTests.Fonts.ArefRuqaaInk-Regular.Subset.ttf?assembly=Avalonia.Skia.UnitTests";

        private const string ArefBoldUri =
            "resm:Avalonia.Skia.UnitTests.Fonts.ArefRuqaaInk-Bold.Subset.ttf?assembly=Avalonia.Skia.UnitTests";

        private const string EmojiUri =
            "resm:Avalonia.Skia.UnitTests.Assets.TwitterColorEmoji-SVGinOT.ttf?assembly=Avalonia.Skia.UnitTests";

        private const string NotoMonoUri =
            "resm:Avalonia.Skia.UnitTests.Assets.NotoMono-Regular.ttf?assembly=Avalonia.Skia.UnitTests";

        private static SKTypeface LoadTypeface(string uri)
        {
            var assetLoader = AvaloniaLocator.Current.GetRequiredService<IAssetLoader>();

            using var stream = assetLoader.Open(new Uri(uri, UriKind.Absolute));
            using var data = SKData.Create(stream);

            return SKTypeface.FromData(data) ??
                   throw new InvalidOperationException($"Could not load the test font {uri}.");
        }
    }
}
