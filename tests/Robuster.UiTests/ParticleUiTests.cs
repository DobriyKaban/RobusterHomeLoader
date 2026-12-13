using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Robuster.App.Services;
using Xunit;

namespace Robuster.UiTests;

public sealed class ParticleUiTests
{
    [AvaloniaFact]
    public void ParticleImages_AreAutoCroppedToCircle()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-particles-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(directory, "src");
        Directory.CreateDirectory(sourceDir);
        try
        {
            var source = Path.Combine(sourceDir, "source.png");
            using (var asset = AssetLoader.Open(new Uri("avares://Robuster.App/Assets/glow.png")))
            using (var file = File.Create(source))
                asset.CopyTo(file);

            var result = ParticleAssets.AddImage(source, directory);

            Assert.True(File.Exists(result.Path));
            Assert.True(result.Cropped);
            Assert.Single(ParticleAssets.GetImages(directory));

            using var bitmap = new Bitmap(result.Path);
            Assert.Equal(128, bitmap.PixelSize.Width);
            Assert.Equal(128, bitmap.PixelSize.Height);

            var corner = new byte[4];
            var handle = GCHandle.Alloc(corner, GCHandleType.Pinned);
            try
            {
                bitmap.CopyPixels(new PixelRect(0, 0, 1, 1), handle.AddrOfPinnedObject(), 4, 4);
            }
            finally
            {
                handle.Free();
            }

            Assert.Equal(0, corner[3]);
        }
        finally
        {
            ParticleAssets.Clear(directory);
            Directory.Delete(directory, true);
        }
    }

    [AvaloniaFact]
    public void ParticleMode_SwitchesAndNotifies()
    {
        var notified = 0;
        void Handler() => notified++;
        ParticleSettings.Changed += Handler;
        try
        {
            ParticleSettings.SetMode(ParticleSettings.Images);
            Assert.Equal(ParticleSettings.Images, ParticleSettings.Mode);
            ParticleSettings.SetMode(ParticleSettings.Orbs);
            Assert.Equal(ParticleSettings.Orbs, ParticleSettings.Mode);
            Assert.Equal(2, notified);
        }
        finally
        {
            ParticleSettings.Changed -= Handler;
        }
    }
}