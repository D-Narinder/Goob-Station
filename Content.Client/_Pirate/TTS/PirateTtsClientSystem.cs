// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Common.CCVar;
using Content.Shared._Pirate.TTS;
using Robust.Client.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.Client._Pirate.TTS;

public sealed class PirateTtsClientSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IAudioManager _audioManager = default!;
    [Dependency] private readonly INetManager _netManager = default!;

    private AudioSystem? _audioSystem;

    private float _volume01;

    private readonly Dictionary<EntityUid, PirateTtsStreamManager> _streams = new();
    private PirateTtsStreamManager? _previewStream;

    public override void Initialize()
    {
        base.Initialize();

        _audioSystem ??= EntityManager.System<AudioSystem>();

        _volume01 = _cfg.GetCVar(PirateCVars.TtsVolume);
        _cfg.OnValueChanged(PirateCVars.TtsVolume, OnVolumeChanged, true);

        _netManager.RegisterNetMessage<MsgPirateTtsAudio>(OnTtsAudio);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _cfg.UnsubValueChanged(PirateCVars.TtsVolume, OnVolumeChanged);

        foreach (var stream in _streams.Values)
            stream.Dispose();
        _streams.Clear();

        _previewStream?.Dispose();
        _previewStream = null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _previewStream?.Update();

        List<EntityUid>? toRemove = null;
        foreach (var (uid, stream) in _streams)
        {
            stream.Update();

            if (!EntityManager.EntityExists(uid))
            {
                toRemove ??= new List<EntityUid>();
                toRemove.Add(uid);
            }
        }

        if (toRemove != null)
        {
            foreach (var uid in toRemove)
            {
                if (_streams.TryGetValue(uid, out var stream))
                {
                    stream.Dispose();
                    _streams.Remove(uid);
                }
            }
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

        _audioSystem ??= EntityManager.System<AudioSystem>();

        if (msg.SourceEntity == null)
        {
            _previewStream ??= new PirateTtsStreamManager(_audioManager, _audioSystem, null);
            _previewStream.SetVolume01(_volume01);
            _previewStream.AddFrame(msg.PcmData, msg.IsWhisper);
            return;
        }

        var sourceUid = EntityManager.GetEntity(msg.SourceEntity.Value);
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

    public void RequestPreview(string voiceId, int ratePct, int pitchHz)
    {
        RaiseNetworkEvent(new RequestPirateTtsPreviewEvent(voiceId, ratePct, pitchHz));
    }
}
