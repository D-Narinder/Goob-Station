// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Common.CCVar;
using Content.Shared._Pirate.TTS;
using Robust.Client;
using Robust.Client.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.Client._Pirate.TTS;

public sealed class PirateTtsClientManager : IPirateTtsManager
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IAudioManager _audioManager = default!;
    [Dependency] private readonly IEntityManager _entManager = default!;
    [Dependency] private readonly INetManager _netManager = default!;
    [Dependency] private readonly IBaseClient _baseClient = default!;

    private AudioSystem? _audioSystem;

    private float _volume01;

    private readonly Dictionary<EntityUid, PirateTtsStreamManager> _streams = new();
    private PirateTtsStreamManager? _previewStream;

    private bool _initialized;

    public void Initialize()
    {
        if (_initialized)
            return;

        _initialized = true;

        IoCManager.InjectDependencies(this);

        _volume01 = _cfg.GetCVar(PirateCVars.TtsVolume);
        _cfg.OnValueChanged(PirateCVars.TtsVolume, OnVolumeChanged, true);

        // IMPORTANT: NetMessages must be registered BEFORE the string-table handshake.
        // Doing this in an EntitySystem (Initialize) is too late and breaks reconnects.
        _netManager.RegisterNetMessage<MsgPirateTtsAudio>(OnTtsAudio);

        _baseClient.RunLevelChanged += OnRunLevelChanged;
    }

    public void Shutdown()
    {
        if (!_initialized)
            return;

        _initialized = false;

        _cfg.UnsubValueChanged(PirateCVars.TtsVolume, OnVolumeChanged);
        _baseClient.RunLevelChanged -= OnRunLevelChanged;

        foreach (var stream in _streams.Values)
            stream.Dispose();
        _streams.Clear();

        _previewStream?.Dispose();
        _previewStream = null;
    }

    public void Update()
    {
        if (!_initialized)
            return;

        // Avoid playing / creating audio entities outside of gameplay.
        if (!_baseClient.RunLevel.IsInGameLike())
        {
            _previewStream?.Clear();
            foreach (var s in _streams.Values)
                s.Clear();
            return;
        }

        _previewStream?.Update();

        List<EntityUid>? toRemove = null;
        foreach (var (uid, stream) in _streams)
        {
            stream.Update();

            if (!_entManager.EntityExists(uid))
            {
                toRemove ??= new List<EntityUid>();
                toRemove.Add(uid);
            }
        }

        if (toRemove != null)
        {
            foreach (var uid in toRemove)
            {
                if (_streams.Remove(uid, out var stream))
                    stream.Dispose();
            }
        }
    }

    public void RequestPreview(string voiceId, int ratePct, int pitchHz)
    {
        if (string.IsNullOrWhiteSpace(voiceId))
            return;

        ratePct = Math.Clamp(ratePct, 0, 45);
        pitchHz = Math.Clamp(pitchHz, -50, 50);

        _entManager.EntityNetManager.SendSystemNetworkMessage(new RequestPirateTtsPreviewEvent(voiceId, ratePct, pitchHz));
    }

    private void OnRunLevelChanged(object? sender, RunLevelChangedEventArgs args)
    {
        // Ensure we don't keep playing/queueing audio across disconnects.
        if (args.NewLevel == ClientRunLevel.Initialize)
        {
            _previewStream?.Clear();
            foreach (var s in _streams.Values)
                s.Clear();
        }
    }

    private void OnVolumeChanged(float value)
    {
        _volume01 = value;

        if (_volume01 <= 0f)
        {
            // Hard mute: stop / clear all queued audio.
            _previewStream?.Clear();
            foreach (var s in _streams.Values)
                s.Clear();
            return;
        }

        _previewStream?.SetVolume01(_volume01);
        foreach (var s in _streams.Values)
            s.SetVolume01(_volume01);
    }

    private void OnTtsAudio(MsgPirateTtsAudio msg)
    {
        if (_volume01 <= 0f)
            return;

        if (msg.PcmData == null || msg.PcmData.Length == 0)
            return;

        // During connecting / shutdown, AudioSystem may not be in a state where it can spawn audio entities.
        if (!_baseClient.RunLevel.IsInGameLike())
            return;

        _audioSystem ??= _entManager.System<AudioSystem>();

        if (msg.SourceEntity == null)
        {
            _previewStream ??= new PirateTtsStreamManager(_audioManager, _audioSystem, null);
            _previewStream.SetVolume01(_volume01);
            _previewStream.AddFrame(msg.PcmData, msg.IsWhisper);
            return;
        }

        var sourceUid = _entManager.GetEntity(msg.SourceEntity.Value);
        if (!sourceUid.IsValid())
            return;

        if (!_streams.TryGetValue(sourceUid, out var streamManager))
        {
            streamManager = new PirateTtsStreamManager(_audioManager, _audioSystem, sourceUid);
            streamManager.SetVolume01(_volume01);
            _streams[sourceUid] = streamManager;
        }

        streamManager.AddFrame(msg.PcmData, msg.IsWhisper);
    }
}
