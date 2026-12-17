using System.Diagnostics;
using System.Text;
using Robuster.Engine;
using Xunit;

namespace Robuster.Tests;

public sealed class RuntimeInjectorTests
{
    [Fact]
    public void BuildScratchPage_EncodesStringsAndJumpsAtExpectedOffsets()
    {
        var bootstrap = @"C:\injector\bootstrap.dll";
        var payload = @"C:\mods\SamplePatch.dll";
        var page = RuntimeInjectorService.BuildScratchPage(
            bootstrap,
            payload,
            "",
            "Initialize",
            0x00000200_00000000UL,
            0x00007FF8_00001000UL,
            0x00007FF8_00002000UL,
            0x00007FF8_00003000UL);

        Assert.Equal(0x2000, page.Length);
        Assert.Equal(0x48, page[0]);
        Assert.Equal(0x2E, page[30]);
        Assert.Equal(0x10, page[60]);
        Assert.Equal(0x05, page[76]);
        Assert.Equal(0xB9, page[77]);

        var dataText = Encoding.Unicode.GetString(page, 0x1000, 200);
        Assert.StartsWith(bootstrap + "\0" + payload + "\0\0Initialize\0", dataText);

        var pageTextAscii = Encoding.ASCII.GetString(page, 0x1000, 400);
        Assert.Contains("payload_loader_start\0", pageTextAscii);
    }

    [Fact]
    public void BuildScratchPage_ThrowsWhenPathsExceedScratchLimit()
    {
        var huge = new string('a', 5000);
        Assert.Throws<InvalidOperationException>(() => RuntimeInjectorService.BuildScratchPage(
            huge,
            huge,
            "",
            "Initialize",
            0x100000,
            1,
            2,
            3));
    }

    [Theory]
    [InlineData(0u, "Успешно")]
    [InlineData(0x80070002u, "Файл сборки payload не найден")]
    [InlineData(0x80008082u, "Hostfxr: не загружен в целевой процесс")]
    [InlineData(0x80131513u, "Не найден метод Initialize()/Entry() и классы [HarmonyPatch]")]
    public void DecodeHResult_ReturnsClearDiagnosticMessages(uint code, string expected)
    {
        Assert.Equal(expected, RuntimeInjectorService.DecodeHResult(code));
    }

    [Fact]
    public async Task InjectAsync_MissingPayloadReturnsFileNotFound()
    {
        var injector = new RuntimeInjectorService();
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.dll");

        var result = await injector.InjectAsync(Environment.ProcessId, missingPath);

        Assert.False(result.Success);
    }

    [Fact]
    public void TrackAndUntrackGameProcess_DoesNotThrow()
    {
        var injector = new RuntimeInjectorService();
        using var current = Process.GetCurrentProcess();
        injector.TrackGameProcess(current);
        injector.UntrackGameProcess(current.Id);
    }
}

