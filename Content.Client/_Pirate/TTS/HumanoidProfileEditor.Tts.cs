// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client._Pirate.TTS;
using Content.Shared._Pirate.TTS;
using Robust.Shared.Prototypes;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private List<PirateTtsVoicePrototype> _pirateTtsVoices = new();
    private bool _updatingPirateTts;

    private void InitializePirateTts()
    {
        PirateTtsVoiceButton.OnItemSelected += args =>
        {
            if (Profile is null)
                return;

            if (_updatingPirateTts)
                return;

            PirateTtsVoiceButton.SelectId(args.Id);

            if (args.Id <= 0)
            {
                SetPirateTtsVoice(null);
                return;
            }

            var idx = args.Id - 1;
            if (idx < 0 || idx >= _pirateTtsVoices.Count)
                return;

            SetPirateTtsVoice(_pirateTtsVoices[idx].ID);
        };

        PirateTtsRateSlider.OnValueChanged += _ =>
        {
            if (Profile is null || _updatingPirateTts)
                return;

            SetPirateTtsRate((int) PirateTtsRateSlider.Value);
        };

        PirateTtsPitchSlider.OnValueChanged += _ =>
        {
            if (Profile is null || _updatingPirateTts)
                return;

            SetPirateTtsPitch((int) PirateTtsPitchSlider.Value);
        };

        PirateTtsPreviewButton.OnPressed += _ => PlayPirateTtsPreview();
    }

    private void UpdatePirateTts()
    {
        if (Profile is null)
            return;

        _updatingPirateTts = true;

        _pirateTtsVoices = _prototypeManager
            .EnumeratePrototypes<PirateTtsVoicePrototype>()
            .Where(v => v.RoundStart && (v.Sex is null || v.Sex == Profile.Sex))
            .OrderBy(v => Loc.GetString(v.Name))
            .ToList();

        PirateTtsVoiceButton.Clear();
        PirateTtsVoiceButton.AddItem(Loc.GetString("pirate-tts-voice-none"), 0);

        var selectedId = 0;
        for (var i = 0; i < _pirateTtsVoices.Count; i++)
        {
            var voice = _pirateTtsVoices[i];
            PirateTtsVoiceButton.AddItem(Loc.GetString(voice.Name), i + 1);

            if (Profile.TtsVoiceId != null && voice.ID == Profile.TtsVoiceId.Value)
                selectedId = i + 1;
        }

        PirateTtsVoiceButton.SelectId(selectedId);

        PirateTtsRateSlider.Value = Math.Clamp(Profile.TtsRatePct, 0, 45);
        PirateTtsPitchSlider.Value = Math.Clamp(Profile.TtsPitchHz, -50, 50);

        _updatingPirateTts = false;
    }

    private void PlayPirateTtsPreview()
    {
        if (Profile is null)
            return;

        if (Profile.TtsVoiceId == null)
            return;

        _entManager.System<PirateTtsClientSystem>()
            .RequestPreview(Profile.TtsVoiceId.Value.ToString(), Profile.TtsRatePct, Profile.TtsPitchHz);
    }

    private void SetPirateTtsVoice(ProtoId<PirateTtsVoicePrototype>? voiceId)
    {
        Profile = Profile?.WithTtsVoice(voiceId);
        IsDirty = true;
    }

    private void SetPirateTtsRate(int ratePct)
    {
        Profile = Profile?.WithTtsRatePct(ratePct);
        IsDirty = true;
    }

    private void SetPirateTtsPitch(int pitchHz)
    {
        Profile = Profile?.WithTtsPitchHz(pitchHz);
        IsDirty = true;
    }
}
