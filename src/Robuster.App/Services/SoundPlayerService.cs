using NAudio.Vorbis;
using NAudio.Wave;

namespace Robuster.App.Services;

public static class SoundPlayerService
{
    private static WaveOutEvent? _output;
    private static VorbisWaveReader? _reader;

    public static event Action? PlaybackStopped;

    public static bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

    public static void Play(byte[] oggBytes)
    {
        Stop();
        try
        {
            var reader = new VorbisWaveReader(new MemoryStream(oggBytes, false));
            var output = new WaveOutEvent();
            output.Init(reader);
            output.PlaybackStopped += (_, _) =>
            {
                Cleanup();
                PlaybackStopped?.Invoke();
            };
            _reader = reader;
            _output = output;
            output.Play();
        }
        catch
        {
            Cleanup();
            PlaybackStopped?.Invoke();
        }
    }

    public static void Stop()
    {
        if (_output == null) return;
        Cleanup();
        PlaybackStopped?.Invoke();
    }

    private static void Cleanup()
    {
        _output?.Dispose();
        _output = null;
        _reader?.Dispose();
        _reader = null;
    }
}
