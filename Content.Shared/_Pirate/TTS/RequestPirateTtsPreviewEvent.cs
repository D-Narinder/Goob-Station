// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.TTS;

/// <summary>
/// Client -> server request to synthesize a short preview using the provided settings.
/// </summary>
[Serializable, NetSerializable]
public sealed class RequestPirateTtsPreviewEvent(string voiceId, int ratePct, int pitchHz) : EntityEventArgs
{
    public string VoiceId { get; } = voiceId;
    public int RatePct { get; } = ratePct;
    public int PitchHz { get; } = pitchHz;
}
