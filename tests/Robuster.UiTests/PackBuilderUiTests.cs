using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Robuster.App.PackBuilder;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using SkiaSharp;
using Xunit;

namespace Robuster.UiTests;

public sealed class PackBuilderUiTests
{
    [AvaloniaFact]
    public async Task PackBuilderToolOpensIndexesAndCompilesPack()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "robuster_pb_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var rsiDir = Path.Combine(tempRoot, "Resources", "Textures", "Items", "TestItem.rsi");
            Directory.CreateDirectory(rsiDir);
            File.WriteAllText(Path.Combine(rsiDir, "meta.json"), """
                {
                  "version": 1,
                  "size": { "x": 32, "y": 32 },
                  "states": [ { "name": "icon" } ]
                }
                """);
            WriteSolidPng(Path.Combine(rsiDir, "icon.png"), 32, 32, SKColors.CornflowerBlue);

            var entDir = Path.Combine(tempRoot, "Resources", "Prototypes", "Entities");
            Directory.CreateDirectory(entDir);
            File.WriteAllText(Path.Combine(entDir, "test_item.yml"), """
                - type: entity
                  id: TestPackItem
                  name: Test Pack Item
                  components:
                  - type: Sprite
                    sprite: Items/TestItem.rsi
                    state: icon
                """);

            var replacementPng = Path.Combine(tempRoot, "custom.png");
            WriteSolidPng(replacementPng, 16, 16, SKColors.Crimson);

            using var context = new LauncherTestContext();
            var window = new MainWindow { DataContext = context.Main, Width = 1280, Height = 820 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            try
            {
                context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "tools"));
                Dispatcher.UIThread.RunJobs();

                var tools = Assert.IsType<ToolsViewModel>(context.Main.CurrentPage);
                Assert.Contains(tools.Tools, tool => tool.Id == "packbuilder");

                tools.OpenTool("packbuilder");
                Dispatcher.UIThread.RunJobs();
                Assert.True(tools.IsPackBuilderToolSelected);

                var pb = tools.PackBuilder;
                await pb.SetGameFolderAndScanAsync(tempRoot);
                Dispatcher.UIThread.RunJobs();

                Assert.True(pb.HasGame);
                Assert.Single(pb.RsisView);
                Assert.Single(pb.EntitiesView);
                Assert.NotNull(pb.SelectedRsi);
                Assert.NotEmpty(pb.CurrentStates);

                pb.PackName = "TestUiPack";
                pb.StartReplaceStateCommand.Execute(pb.CurrentStates[0]);
                pb.SetReplacementPngFile(replacementPng);
                pb.ConfirmReplacementCommand.Execute(null);

                Assert.Single(pb.Replacements);

                var outDir = Path.Combine(tempRoot, "out");
                await pb.ExportFolderToAsync(outDir);
                var exportedIcon = Path.Combine(outDir, "TestUiPack", "Resources", "Textures", "Items", "TestItem.rsi", "icon.png");
                Assert.True(File.Exists(exportedIcon));
                Assert.True(File.Exists(Path.Combine(outDir, "TestUiPack", "meta.json")));

                using (var compiledBmp = SKBitmap.Decode(exportedIcon))
                {
                    Assert.NotNull(compiledBmp);
                    Assert.Equal(32, compiledBmp!.Width);
                    Assert.Equal(32, compiledBmp.Height);
                }

                var outZip = Path.Combine(outDir, "TestUiPack.zip");
                await pb.CompileZipToAsync(outZip);
                Assert.True(File.Exists(outZip));

                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [AvaloniaFact]
    public async Task PackBuilderSupportsCompiledRsicAndMergedForkEntities()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "robuster_rsic_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var texDir = Path.Combine(tempRoot, "Resources", "Textures", "_Sunrise", "Objects");
            Directory.CreateDirectory(texDir);

            var rsicPath = Path.Combine(texDir, "beacon.rsic");
            WriteTestRsic(rsicPath);

            var protoDir = Path.Combine(tempRoot, "Resources", "Prototypes", "_Sunrise", "Entities");
            Directory.CreateDirectory(protoDir);
            File.WriteAllText(Path.Combine(protoDir, "__merged.yml"), """
                --- # BEGIN Prototype
                - type: entity
                  id: BaseBeacon
                  abstract: true
                  components:
                  - type: Sprite
                    sprite: _Sunrise/Objects/beacon.rsi
                    state: pulse
                --- # END
                - type: entity
                  parent: [UnusedParent, BaseBeacon]
                  id: SunriseBeacon
                  name: Sunrise Beacon
                """);

            var indexer = new PackGameIndexer();
            var index = await indexer.BuildFromDirectoryAsync(tempRoot, null);

            Assert.Single(index.Rsis);
            var rsi = index.Rsis[0];
            Assert.Equal("/Textures/_Sunrise/Objects/beacon.rsi", rsi.CanonicalPath);
            Assert.True(rsi.IsCompiledRsic);
            Assert.Equal(2, rsi.States.Count);
            Assert.Equal(1, rsi.States[0].Frames);
            Assert.Equal(0, rsi.States[0].BaseCellIndex);
            Assert.Equal(2, rsi.States[1].Frames);
            Assert.Equal(1, rsi.States[1].BaseCellIndex);

            Assert.True(index.EntityById.TryGetValue("SunriseBeacon", out var ent));
            Assert.NotNull(ent!.MainRsi);
            Assert.Equal("pulse", ent.MainState);

            var frame0 = PackSpriteService.LoadStatePng(rsi, rsi.States[0], 0, 0);
            var frame1 = PackSpriteService.LoadStatePng(rsi, rsi.States[1], 1, 0);
            Assert.NotNull(frame0);
            Assert.NotNull(frame1);
            using (var bmp0 = SKBitmap.Decode(frame0))
            using (var bmp1 = SKBitmap.Decode(frame1))
            {
                Assert.Equal(SKColors.Red, bmp0.GetPixel(0, 0));
                Assert.Equal(SKColors.Lime, bmp1.GetPixel(0, 0));
            }

            PackCompiler.Index = index;
            var repPng = Path.Combine(tempRoot, "override.png");
            WriteSolidPng(repPng, 32, 32, SKColors.Yellow);
            var exportRoot = Path.Combine(tempRoot, "out");
            var res = await PackCompiler.ExportFolderAsync(new CompileRequest(
                "RsicPack",
                "Tester",
                "1.0.0",
                "Test",
                "",
                null,
                [new ReplacementDef
                {
                    Kind = ReplacementKind.StatePng,
                    TargetRsi = rsi.CanonicalPath,
                    TargetState = "pulse",
                    SourcePngPath = repPng
                }]), exportRoot, null);

            Assert.True(res.Success);
            Assert.True(File.Exists(Path.Combine(res.OutputPath, "Resources", "Textures", "_Sunrise", "Objects", "beacon.rsi", "meta.json")));
            Assert.True(File.Exists(Path.Combine(res.OutputPath, "Resources", "Textures", "_Sunrise", "Objects", "beacon.rsi", "icon.png")));
            Assert.True(File.Exists(Path.Combine(res.OutputPath, "Resources", "Textures", "_Sunrise", "Objects", "beacon.rsi", "pulse.png")));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static void WriteTestRsic(string path)
    {
        using var bmp = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            using var p0 = new SKPaint { Color = SKColors.Red };
            using var p1 = new SKPaint { Color = SKColors.Blue };
            using var p2 = new SKPaint { Color = SKColors.Lime };
            canvas.DrawRect(0, 0, 32, 32, p0);
            canvas.DrawRect(32, 0, 32, 32, p1);
            canvas.DrawRect(0, 32, 32, 32, p2);
        }

        using var img = SKImage.FromBitmap(bmp);
        using var pngData = img.Encode(SKEncodedImageFormat.Png, 100);
        var rawPng = pngData.ToArray();

        var metaJson = """
            {
              "version": 1,
              "size": { "x": 32, "y": 32 },
              "states": [
                { "name": "icon" },
                { "name": "pulse", "delays": [[0.15, 0.15]] }
              ]
            }
            """;

        var metaKey = System.Text.Encoding.ASCII.GetBytes("robusttoolbox_rsic_meta\0");
        var metaVal = System.Text.Encoding.UTF8.GetBytes(metaJson);
        var chunkPayload = new byte[metaKey.Length + metaVal.Length];
        Buffer.BlockCopy(metaKey, 0, chunkPayload, 0, metaKey.Length);
        Buffer.BlockCopy(metaVal, 0, chunkPayload, metaKey.Length, metaVal.Length);

        using var ms = new MemoryStream();
        ms.Write(rawPng, 0, 8);

        var pos = 8;
        while (pos + 12 <= rawPng.Length)
        {
            var len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(rawPng.AsSpan(pos, 4));
            var type = System.Text.Encoding.ASCII.GetString(rawPng, pos + 4, 4);
            var totalChunkLen = 12 + len;
            ms.Write(rawPng, pos, totalChunkLen);
            if (type == "IHDR")
            {
                WritePngChunk(ms, "tEXt", chunkPayload);
            }
            pos += totalChunkLen;
        }

        File.WriteAllBytes(path, ms.ToArray());
    }

    [AvaloniaFact]
    public void ToolsTabIsLazyAndMultiDirectionTileRendersAllFourDirections()
    {
        using var context = new LauncherTestContext();
        var tools = new ToolsViewModel();
        Assert.False(tools.PackBuilder.IsIndexing);
        Assert.False(tools.PackBuilder.HasGame);

        var window = new MainWindow { DataContext = context.Main, Width = 1280, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Null(window.FindControl<StackPanel>("SidebarStationCard"));
        }
        finally
        {
            window.Close();
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "robuster_dir_tile_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using (var strip = new SKBitmap(32, 128, SKColorType.Rgba8888, SKAlphaType.Unpremul))
            using (var canvas = new SKCanvas(strip))
            {
                using var p0 = new SKPaint { Color = SKColors.Transparent };
                using var p1 = new SKPaint { Color = SKColors.Red };
                using var p2 = new SKPaint { Color = SKColors.Lime };
                using var p3 = new SKPaint { Color = SKColors.Blue };
                canvas.DrawRect(0, 0, 32, 32, p0);
                canvas.DrawRect(0, 32, 32, 32, p1);
                canvas.DrawRect(0, 64, 32, 32, p2);
                canvas.DrawRect(0, 96, 32, 32, p3);
                using var img = SKImage.FromBitmap(strip);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(Path.Combine(tempDir, "equipped-BACKPACK.png"), data.ToArray());
            }

            var rsi = new RsiModel
            {
                CanonicalPath = "/Textures/Test/pack.rsi",
                AbsolutePath = tempDir,
                Width = 32,
                Height = 32,
                States =
                [
                    new RsiStateModel
                    {
                        Name = "equipped-BACKPACK",
                        Directions = 4,
                        Frames = 1,
                        FileName = "equipped-BACKPACK.png"
                    }
                ]
            };

            var tile = PackSpriteService.LoadStateTilePng(rsi, rsi.States[0], 160);
            Assert.NotNull(tile);
            using var tileBmp = SKBitmap.Decode(tile);
            Assert.Equal((byte)0, tileBmp.GetPixel(10, 10).Alpha);
            Assert.Equal(SKColors.Red, tileBmp.GetPixel(tileBmp.Width - 10, 10));
            Assert.Equal(SKColors.Lime, tileBmp.GetPixel(10, tileBmp.Height - 10));
            Assert.Equal(SKColors.Blue, tileBmp.GetPixel(tileBmp.Width - 10, tileBmp.Height - 10));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static void WritePngChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        stream.Write(lenBuf);

        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        Span<byte> crcBuf = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBuf, 0);
        stream.Write(crcBuf);
    }

    [AvaloniaFact]
    public async Task PerDirectionReplacementMergesSelectedDirectionsWithoutOverwritingOthers()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "robuster_dir_replace_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var rsiDir = Path.Combine(tempRoot, "Resources", "Textures", "Wear", "suit.rsi");
            Directory.CreateDirectory(rsiDir);
            File.WriteAllText(Path.Combine(rsiDir, "meta.json"), """
                {
                  "version": 1,
                  "size": { "x": 32, "y": 32 },
                  "states": [
                    { "name": "equipped-OUTERCLOTHING", "directions": 4 }
                  ]
                }
                """);

            using (var strip = new SKBitmap(32, 128, SKColorType.Rgba8888, SKAlphaType.Unpremul))
            using (var canvas = new SKCanvas(strip))
            {
                using var p0 = new SKPaint { Color = SKColors.Cyan };
                using var p1 = new SKPaint { Color = SKColors.Magenta };
                using var p2 = new SKPaint { Color = SKColors.Lime };
                using var p3 = new SKPaint { Color = SKColors.Blue };
                canvas.DrawRect(0, 0, 32, 32, p0);
                canvas.DrawRect(0, 32, 32, 32, p1);
                canvas.DrawRect(0, 64, 32, 32, p2);
                canvas.DrawRect(0, 96, 32, 32, p3);
                using var img = SKImage.FromBitmap(strip);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(Path.Combine(rsiDir, "equipped-OUTERCLOTHING.png"), data.ToArray());
            }

            var northPng = Path.Combine(tempRoot, "north.png");
            var westPng = Path.Combine(tempRoot, "west.png");
            WriteSolidPng(northPng, 32, 32, SKColors.Red);
            WriteSolidPng(westPng, 32, 32, SKColors.Yellow);

            var pb = new PackBuilderViewModel();
            await pb.SetGameFolderAndScanAsync(tempRoot);
            Assert.NotNull(pb.SelectedState);
            Assert.True(pb.HasMultipleDirections);
            Assert.Equal(4, pb.SelectedStateDirections.Count);

            pb.StartReplaceDirectionCommand.Execute(pb.SelectedStateDirections[1]);
            Assert.Contains("Север", pb.ReplacementTargetText);
            pb.SetReplacementPngFile(northPng);
            pb.ConfirmReplacementCommand.Execute(null);

            pb.StartReplaceDirectionCommand.Execute(pb.SelectedStateDirections[3]);
            Assert.Contains("Запад", pb.ReplacementTargetText);
            pb.SetReplacementPngFile(westPng);
            pb.ConfirmReplacementCommand.Execute(null);

            Assert.Equal(2, pb.Replacements.Count);

            var outDir = Path.Combine(tempRoot, "out");
            await pb.ExportFolderToAsync(outDir);
            var outPng = Path.Combine(outDir, "RobusterPack", "Resources", "Textures", "Wear", "suit.rsi", "equipped-OUTERCLOTHING.png");
            Assert.True(File.Exists(outPng));
            using (var merged = SKBitmap.Decode(outPng))
            {
                Assert.Equal(32, merged.Width);
                Assert.Equal(128, merged.Height);
                Assert.Equal(SKColors.Cyan, merged.GetPixel(16, 16));
                Assert.Equal(SKColors.Red, merged.GetPixel(16, 48));
                Assert.Equal(SKColors.Lime, merged.GetPixel(16, 80));
                Assert.Equal(SKColors.Yellow, merged.GetPixel(16, 112));
            }

            var zipPath = Path.Combine(outDir, "pack.zip");
            await pb.CompileZipToAsync(zipPath);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            Assert.Single(archive.Entries, e => e.FullName.EndsWith("equipped-OUTERCLOTHING.png", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    private static void WriteSolidPng(string path, int w, int h, SKColor color)
    {
        using var bmp = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bmp.Erase(color);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}

