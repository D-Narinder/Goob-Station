// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Client.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.TTS;

public sealed class PirateTtsStreamManager : IDisposable
{
    private const int SampleRate = 48000;
    private const int Channels = 1;
    private const int BytesPerSample = 2;

    private readonly Queue<QueuedFrame> _queue = new();
    private readonly object _lock = new();

    private readonly IAudioManager _audioManager;
    private readonly AudioSystem _audioSystem;
    private readonly IGameTiming _timing;
    private readonly ISawmill _sawmill;

    private readonly EntityUid? _sourceEntity;

    private bool _isPlaying;
    private bool _disposed;
    private TimeSpan? _expectedChunkEnd;

    private float _volumeDb = -8f;

    public PirateTtsStreamManager(IAudioManager audioManager, AudioSystem audioSystem, EntityUid? sourceEntity)
    {
        _audioManager = audioManager;
        _audioSystem = audioSystem;
        _sourceEntity = sourceEntity;
        _timing = IoCManager.Resolve<IGameTiming>();
        _sawmill = Logger.GetSawmill("pirate_tts");
    }

    public void SetVolume01(float volume)
    {
        // Map 0..1 to [-32..0] dB.
        _volumeDb = -32f + 32f * Math.Clamp(volume, 0f, 1f);
    }

    public void Clear()
    {
        lock (_lock)
        {
            _queue.Clear();
            _isPlaying = false;
            _expectedChunkEnd = null;
        }
    }

    public void AddFrame(byte[] pcmData, bool isWhisper)
    {
        if (_disposed)
            return;

        if (pcmData.Length <= 0)
            return;

        // Ensure even number of bytes (16-bit samples).
        var length = pcmData.Length & ~1;
        if (length <= 0)
            return;

        var copy = new byte[length];
        Buffer.BlockCopy(pcmData, 0, copy, 0, length);

        lock (_lock)
        {
            _queue.Enqueue(new QueuedFrame(copy, isWhisper));

            if (!_isPlaying && _queue.Count >= 2)
            {
                _isPlaying = true;
                PlayNextChunk();
            }
        }
    }

    public void Update()
    {
        if (_disposed || !_isPlaying)
            return;

        if (_expectedChunkEnd == null)
        {
            bool hasAny;
            lock (_lock) { hasAny = _queue.Count > 0; }

            if (hasAny)
                PlayNextChunk();
            else
                _isPlaying = false;

            return;
        }

        if (_timing.CurTime >= _expectedChunkEnd.Value)
        {
            _expectedChunkEnd = null;
            PlayNextChunk();
        }
    }

    private void PlayNextChunk()
    {
        if (_disposed)
            return;

        byte[]? data;
        var isWhisper = false;

        lock (_lock)
        {
            if (_queue.Count == 0)
            {
                _isPlaying = false;
                _expectedChunkEnd = null;
                return;
            }

            // Combine a few frames to reduce overhead, but don't mix whisper/non-whisper.
            var first = _queue.Dequeue();
            isWhisper = first.IsWhisper;

            var bytes = new List<byte[]>(capacity: 4) { first.Data };
            while (_queue.Count > 0 && bytes.Count < 4 && _queue.Peek().IsWhisper == isWhisper)
                bytes.Add(_queue.Dequeue().Data);

            var total = 0;
            foreach (var b in bytes)
                total += b.Length;

            data = new byte[total];
            var offset = 0;
            foreach (var b in bytes)
            {
                Buffer.BlockCopy(b, 0, data, offset, b.Length);
                offset += b.Length;
            }
        }

        if (data == null || data.Length == 0)
        {
            _expectedChunkEnd = null;
            return;
        }

        try
        {
            var duration = TimeSpan.FromSeconds((double) data.Length / (SampleRate * Channels * BytesPerSample));

            var shorts = BytesToShorts(data);
            var audioStream = _audioManager.LoadAudioRaw(shorts, Channels, SampleRate);
            if (audioStream == null)
            {
                _sawmill.Error("Failed to create audio stream for Pirate TTS");
                _expectedChunkEnd = null;
                return;
            }

            var volume = _volumeDb;
            var maxDistance = isWhisper ? 5f : 10f;

            if (isWhisper)
                volume -= 6f;

            var audioParams = AudioParams.Default
                .WithVolume(volume)
                .WithMaxDistance(maxDistance);

            var played = _sourceEntity.HasValue && _sourceEntity.Value.IsValid()
                ? _audioSystem.PlayEntity(audioStream, _sourceEntity.Value, null, audioParams)
                : _audioSystem.PlayGlobal(audioStream, null, audioParams);

            if (played == null)
            {
                _expectedChunkEnd = null;
                return;
            }

            _expectedChunkEnd = _timing.CurTime + duration;
        }
        catch (Exception e)
        {
            _sawmill.Error($"Pirate TTS playback error: {e}");
            _expectedChunkEnd = null;
        }
    }

    private static short[] BytesToShorts(byte[] bytes)
    {
        var byteLen = bytes.Length & ~1;
        var shortCount = byteLen / 2;
        var shorts = new short[shortCount];

        for (var i = 0; i < shortCount; i++)
        {
            var b = i * 2;
            shorts[i] = (short) ((bytes[b + 1] << 8) | bytes[b]);
        }

        return shorts;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Clear();
    }

    private readonly record struct QueuedFrame(byte[] Data, bool IsWhisper);
}
