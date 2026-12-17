using System.Text;
using NVorbis;
using OpenTK.Audio.OpenAL;

namespace Robuster.App.Services;

public sealed record SoundMetadata(TimeSpan Duration, int SampleRate, int Channels, string Codec);

public static class SoundPlayerService
{
    private static readonly object Sync = new();
    private static ALDevice _device;
    private static ALContext _context;
    private static int _source;
    private static int _buffer;
    private static CancellationTokenSource? _playback;
    private static float _volume = 0.85f;
    private static TimeSpan _currentDuration;
    private static DateTime _startedUtc;

    public static event Action? PlaybackStopped;
    public static event Action<TimeSpan, TimeSpan>? PlaybackProgress;

    public static bool IsPlaying
    {
        get
        {
            lock (Sync)
            {
                if (_source == 0) return false;
                var state = AL.GetSource(_source, ALGetSourcei.SourceState);
                return (ALSourceState)state == ALSourceState.Playing;
            }
        }
    }

    public static void SetVolume(float volume)
    {
        lock (Sync)
        {
            _volume = Math.Clamp(volume, 0f, 1f);
            if (_source != 0)
                AL.Source(_source, ALSourcef.Gain, _volume);
        }
    }

    public static SoundMetadata? Inspect(byte[] bytes, string extension)
    {
        try
        {
            return Decode(bytes, extension, decodeSamples: false).Metadata;
        }
        catch
        {
            return null;
        }
    }

    public static void Play(byte[] oggBytes) => Play(oggBytes, ".ogg");

    public static SoundMetadata? Play(byte[] bytes, string extension)
    {
        Stop();

        try
        {
            var decoded = Decode(bytes, extension, decodeSamples: true);
            if (decoded.Samples == null || decoded.Samples.Length == 0 || decoded.Metadata == null)
                return decoded.Metadata;

            _currentDuration = decoded.Metadata.Duration;
            PlayPcm(
                decoded.Samples,
                decoded.Metadata.SampleRate,
                decoded.Metadata.Channels == 1 ? ALFormat.Mono16 : ALFormat.Stereo16);
            return decoded.Metadata;
        }
        catch
        {
            Cleanup();
            PlaybackStopped?.Invoke();
            return null;
        }
    }

    private static (short[]? Samples, SoundMetadata? Metadata) Decode(byte[] bytes, string extension, bool decodeSamples)
    {
        if (string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase))
            return DecodeWav(bytes, decodeSamples);
        return DecodeOgg(bytes, decodeSamples);
    }

    private static (short[]? Samples, SoundMetadata? Metadata) DecodeOgg(byte[] oggBytes, bool decodeSamples)
    {
        using var stream = new MemoryStream(oggBytes, false);
        using var vorbis = new VorbisReader(stream);
        var metadata = new SoundMetadata(vorbis.TotalTime, vorbis.SampleRate, vorbis.Channels, "OGG");
        if (!decodeSamples) return (null, metadata);

        var channels = Math.Clamp(vorbis.Channels, 1, 2);
        var samples = new List<short>((int)Math.Min(vorbis.TotalSamples * channels, int.MaxValue / 2));
        var buffer = new float[4096 * vorbis.Channels];
        int count;
        while ((count = vorbis.ReadSamples(buffer, 0, buffer.Length)) > 0)
        {
            if (vorbis.Channels <= 2)
            {
                for (var i = 0; i < count; i++)
                    samples.Add((short)(Math.Clamp(buffer[i], -1f, 1f) * short.MaxValue));
            }
            else
            {
                var frames = count / vorbis.Channels;
                for (var f = 0; f < frames; f++)
                {
                    var b = f * vorbis.Channels;
                    samples.Add((short)(Math.Clamp(buffer[b], -1f, 1f) * short.MaxValue));
                    samples.Add((short)(Math.Clamp(buffer[b + 1], -1f, 1f) * short.MaxValue));
                }
            }
        }
        return (samples.ToArray(), new SoundMetadata(vorbis.TotalTime, vorbis.SampleRate, channels, "OGG"));
    }

    private static (short[]? Samples, SoundMetadata? Metadata) DecodeWav(byte[] wavBytes, bool decodeSamples)
    {
        if (wavBytes.Length < 44) return (null, null);
        using var ms = new MemoryStream(wavBytes, false);
        using var reader = new BinaryReader(ms, Encoding.ASCII);

        var riff = new string(reader.ReadChars(4));
        reader.ReadInt32();
        var wave = new string(reader.ReadChars(4));
        if (riff != "RIFF" || wave != "WAVE") return (null, null);

        short audioFormat = 1;
        short channels = 1;
        int sampleRate = 44100;
        short bitsPerSample = 16;
        byte[]? pcmBytes = null;

        while (ms.Position + 8 <= ms.Length)
        {
            var chunkId = new string(reader.ReadChars(4));
            var chunkSize = reader.ReadInt32();
            if (chunkSize < 0 || ms.Position + chunkSize > ms.Length) break;

            if (chunkId == "fmt ")
            {
                audioFormat = reader.ReadInt16();
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadInt32();
                reader.ReadInt16();
                bitsPerSample = reader.ReadInt16();
                var remaining = chunkSize - 16;
                if (remaining > 0) ms.Position += remaining;
            }
            else if (chunkId == "data")
            {
                if (decodeSamples) pcmBytes = reader.ReadBytes(chunkSize);
                else
                {
                    var bytesPerSample = Math.Max(1, bitsPerSample / 8);
                    var totalFrames = chunkSize / Math.Max(1, channels * bytesPerSample);
                    var duration = sampleRate > 0 ? TimeSpan.FromSeconds((double)totalFrames / sampleRate) : TimeSpan.Zero;
                    return (null, new SoundMetadata(duration, sampleRate, Math.Clamp((int)channels, 1, 2), $"WAV {bitsPerSample}-bit"));
                }
            }
            else
            {
                ms.Position += chunkSize;
            }

            if ((chunkSize & 1) == 1 && ms.Position < ms.Length) ms.Position++;
        }

        if (pcmBytes == null || channels <= 0 || sampleRate <= 0) return (null, null);
        if (audioFormat != 1 && audioFormat != 3) return (null, null);

        var outChannels = Math.Clamp((int)channels, 1, 2);
        var samples = ConvertWavToPcm16(pcmBytes, audioFormat, channels, bitsPerSample, outChannels);
        var frameCount = samples.Length / outChannels;
        var totalDuration = TimeSpan.FromSeconds((double)frameCount / sampleRate);
        return (samples, new SoundMetadata(totalDuration, sampleRate, outChannels, $"WAV {bitsPerSample}-bit"));
    }

    private static short[] ConvertWavToPcm16(byte[] data, short format, short srcChannels, short bitsPerSample, int outChannels)
    {
        var bytesPerSample = Math.Max(1, bitsPerSample / 8);
        var frameSize = srcChannels * bytesPerSample;
        var frames = data.Length / Math.Max(1, frameSize);
        var result = new short[frames * outChannels];

        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < outChannels; c++)
            {
                var srcChannel = Math.Min(c, srcChannels - 1);
                var offset = f * frameSize + srcChannel * bytesPerSample;
                result[f * outChannels + c] = bitsPerSample switch
                {
                    8 => (short)((data[offset] - 128) << 8),
                    16 => BitConverter.ToInt16(data, offset),
                    24 => (short)(BitConverter.ToInt16(data, offset + 1)),
                    32 when format == 3 => (short)(Math.Clamp(BitConverter.ToSingle(data, offset), -1f, 1f) * short.MaxValue),
                    32 => (short)(BitConverter.ToInt32(data, offset) >> 16),
                    _ => 0
                };
            }
        }
        return result;
    }

    private static void PlayPcm(short[] samples, int rate, ALFormat format)
    {
        lock (Sync)
        {
            if (_device.Handle == IntPtr.Zero)
            {
                _device = ALC.OpenDevice(null);
                if (_device.Handle == IntPtr.Zero) return;
            }

            if (_context.Handle == IntPtr.Zero)
            {
                _context = ALC.CreateContext(_device, (int[])null!);
                if (_context.Handle == IntPtr.Zero) return;
            }

            ALC.MakeContextCurrent(_context);
            _source = AL.GenSource();
            _buffer = AL.GenBuffer();
            AL.BufferData(_buffer, format, samples, rate);
            AL.Source(_source, ALSourcef.Gain, _volume);
            AL.SourceQueueBuffer(_source, _buffer);
            AL.SourcePlay(_source);
            _startedUtc = DateTime.UtcNow;
        }

        _playback = new CancellationTokenSource();
        var token = _playback.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested && IsPlaying)
            {
                var elapsed = DateTime.UtcNow - _startedUtc;
                if (elapsed > _currentDuration) elapsed = _currentDuration;
                PlaybackProgress?.Invoke(elapsed, _currentDuration);
                await Task.Delay(80, token).ContinueWith(_ => { });
            }
            if (token.IsCancellationRequested) return;
            PlaybackProgress?.Invoke(_currentDuration, _currentDuration);
            Cleanup();
            PlaybackStopped?.Invoke();
        }, token);
    }

    public static void Stop()
    {
        var had = IsPlaying;
        _playback?.Cancel();
        Cleanup();
        if (had) PlaybackStopped?.Invoke();
    }

    private static void Cleanup()
    {
        lock (Sync)
        {
            if (_source != 0)
            {
                AL.SourceStop(_source);
                AL.DeleteSource(_source);
                _source = 0;
            }

            if (_buffer != 0)
            {
                AL.DeleteBuffer(_buffer);
                _buffer = 0;
            }
        }
    }
}