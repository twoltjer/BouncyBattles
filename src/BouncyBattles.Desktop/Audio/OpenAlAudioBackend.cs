using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Platform;
using NVorbis;
using Silk.NET.OpenAL;

namespace BouncyBattles.Desktop.Audio;

/// <summary>
/// Desktop audio through OpenAL Soft. One background thread owns the OpenAL context: it
/// plays queued effects on a pool of sources and streams the music from OGG files.
/// </summary>
public sealed unsafe class OpenAlAudioBackend : IAudioBackend
{
    private const int Voices = 24;
    private const int StreamBuffers = 4;
    private const double FadeSeconds = 0.8;

    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private volatile bool _running = true;
    private Exception? _startError;

    // Everything below is touched only on the audio thread.
    private AL _al = null!;
    private ALContext _alc = null!;
    private Device* _device;
    private Context* _context;
    private readonly Dictionary<Sound, uint> _buffers = [];
    private readonly uint[] _voices = new uint[Voices];
    private readonly uint[] _musicBuffers = new uint[StreamBuffers];
    private uint _musicSource;
    private VorbisReader? _reader;
    private float[] _decoded = [];
    private short[] _pcm = [];
    private MusicTrack _current;
    private MusicTrack _target;
    private float _fade;
    private float _musicGain = 1;

    private OpenAlAudioBackend()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Audio" };
        _thread.Start();
        _ready.Wait();
        if (_startError != null)
            throw _startError;
    }

    /// <summary>Opens the default audio device, or returns null when there is none or OpenAL can't load.</summary>
    public static IAudioBackend? TryCreate()
    {
        try
        {
            return new OpenAlAudioBackend();
        }
        catch (Exception e)
        {
            Trace.WriteLine($"Audio disabled: {e.Message}");
            return null;
        }
    }

    public void Play(Sound sound, float gain, float pitch) => _commands.Enqueue(() => PlayNow(sound, gain, pitch));

    public void SetMusic(MusicTrack track) => _commands.Enqueue(() => _target = track);

    public void SetMusicGain(float gain) => _commands.Enqueue(() => _musicGain = gain);

    public void Dispose()
    {
        _running = false;
        _thread.Join(1000);
    }

    // ------------------------------------------------------------ audio thread

    private void Run()
    {
        try
        {
            Init();
        }
        catch (Exception e)
        {
            _startError = e;
            _ready.Set();
            return;
        }
        _ready.Set();

        var clock = Stopwatch.StartNew();
        double last = 0;
        while (_running)
        {
            while (_commands.TryDequeue(out var command))
                command();
            double now = clock.Elapsed.TotalSeconds;
            UpdateMusic(now - last);
            last = now;
            Thread.Sleep(15);
        }
        Shutdown();
    }

    private void Init()
    {
        _alc = ALContext.GetApi(true);
        _al = AL.GetApi(true);
        // A null name opens the system's default output device.
        _device = _alc.OpenDevice(null!);
        if (_device == null)
            throw new InvalidOperationException("no audio device");
        _context = _alc.CreateContext(_device, null);
        _alc.MakeContextCurrent(_context);

        foreach (var sound in Enum.GetValues<Sound>())
            _buffers[sound] = LoadEffect(sound);
        for (int i = 0; i < Voices; i++)
        {
            _voices[i] = _al.GenSource();
            _al.SetSourceProperty(_voices[i], SourceFloat.MaxGain, 4f);
        }
        _musicSource = _al.GenSource();
        for (int i = 0; i < StreamBuffers; i++)
            _musicBuffers[i] = _al.GenBuffer();
    }

    private static Stream OpenAsset(string path) => AssetLoader.Open(new Uri($"avares://BouncyBattles/Assets/Audio/{path}"));

    private uint LoadEffect(Sound sound)
    {
        using var reader = new VorbisReader(OpenAsset($"Sfx/{sound.ToString().ToLowerInvariant()}.ogg"), true);
        var samples = new List<short>();
        var chunk = new float[4096];
        int n;
        while ((n = reader.ReadSamples(chunk, 0, chunk.Length)) > 0)
            for (int i = 0; i < n; i++)
                samples.Add(ToPcm(chunk[i]));

        uint buffer = _al.GenBuffer();
        var data = samples.ToArray();
        fixed (short* p = data)
            _al.BufferData(buffer, reader.Channels == 1 ? BufferFormat.Mono16 : BufferFormat.Stereo16, p, data.Length * sizeof(short), reader.SampleRate);
        return buffer;
    }

    private static short ToPcm(float sample) => (short)(Math.Clamp(sample, -1f, 1f) * short.MaxValue);

    private void PlayNow(Sound sound, float gain, float pitch)
    {
        foreach (uint voice in _voices)
        {
            _al.GetSourceProperty(voice, GetSourceInteger.SourceState, out int state);
            if (state == (int)SourceState.Playing)
                continue;
            _al.SetSourceProperty(voice, SourceInteger.Buffer, (int)_buffers[sound]);
            _al.SetSourceProperty(voice, SourceFloat.Gain, gain);
            _al.SetSourceProperty(voice, SourceFloat.Pitch, pitch);
            _al.SourcePlay(voice);
            return;
        }
        // Every voice is busy: drop the sound rather than cut one off.
    }

    private void UpdateMusic(double dt)
    {
        if (_target != _current)
        {
            _fade -= (float)(dt / FadeSeconds);
            if (_fade <= 0 || _reader == null)
            {
                _fade = 0;
                SwitchTrack();
            }
        }
        else if (_fade < 1)
        {
            _fade = Math.Min(1, _fade + (float)(dt / FadeSeconds));
        }

        _al.SetSourceProperty(_musicSource, SourceFloat.Gain, _musicGain * _fade);
        if (_reader == null)
            return;

        _al.GetSourceProperty(_musicSource, GetSourceInteger.BuffersProcessed, out int processed);
        for (; processed > 0; processed--)
        {
            uint buffer = 0;
            _al.SourceUnqueueBuffers(_musicSource, 1, &buffer);
            if (Fill(buffer))
                _al.SourceQueueBuffers(_musicSource, 1, &buffer);
        }

        // Restart after an underrun (the thread was starved long enough to drain the queue).
        _al.GetSourceProperty(_musicSource, GetSourceInteger.SourceState, out int state);
        if (state != (int)SourceState.Playing)
            _al.SourcePlay(_musicSource);
    }

    private void SwitchTrack()
    {
        _al.SourceStop(_musicSource);
        _al.GetSourceProperty(_musicSource, GetSourceInteger.BuffersQueued, out int queued);
        for (; queued > 0; queued--)
        {
            uint buffer = 0;
            _al.SourceUnqueueBuffers(_musicSource, 1, &buffer);
        }
        _reader?.Dispose();
        _reader = null;

        _current = _target;
        if (_current == MusicTrack.None)
            return;

        _reader = new VorbisReader(OpenAsset($"Music/{_current.ToString().ToLowerInvariant()}.ogg"), true);
        foreach (uint b in _musicBuffers)
        {
            uint buffer = b;
            if (Fill(buffer))
                _al.SourceQueueBuffers(_musicSource, 1, &buffer);
        }
        _al.SourcePlay(_musicSource);
    }

    /// <summary>Decodes a quarter second of music into <paramref name="buffer"/>, looping at the end of the track.</summary>
    private bool Fill(uint buffer)
    {
        var reader = _reader!;
        int want = reader.SampleRate / 4 * reader.Channels;
        if (_decoded.Length < want)
        {
            _decoded = new float[want];
            _pcm = new short[want];
        }

        int got = 0;
        bool rewound = false;
        while (got < want)
        {
            int n = reader.ReadSamples(_decoded, got, want - got);
            if (n > 0)
            {
                got += n;
                rewound = false;
                continue;
            }
            if (rewound)
                break; // An empty file; give up rather than spin.
            reader.SeekTo(0);
            rewound = true;
        }
        if (got == 0)
            return false;

        for (int i = 0; i < got; i++)
            _pcm[i] = ToPcm(_decoded[i]);
        fixed (short* p = _pcm)
            _al.BufferData(buffer, reader.Channels == 1 ? BufferFormat.Mono16 : BufferFormat.Stereo16, p, got * sizeof(short), reader.SampleRate);
        return true;
    }

    private void Shutdown()
    {
        _al.SourceStop(_musicSource);
        foreach (uint voice in _voices)
            _al.SourceStop(voice);
        _al.DeleteSource(_musicSource);
        foreach (uint voice in _voices)
            _al.DeleteSource(voice);
        foreach (uint buffer in _musicBuffers)
            _al.DeleteBuffer(buffer);
        foreach (uint buffer in _buffers.Values)
            _al.DeleteBuffer(buffer);
        _reader?.Dispose();
        _alc.MakeContextCurrent(null);
        _alc.DestroyContext(_context);
        _alc.CloseDevice(_device);
    }
}
