// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

namespace Content.Client._Pirate.TTS;

/// <summary>
/// Thin facade for UI code that previously depended on an entity system.
/// Playback + net message registration are handled by <see cref="IPirateTtsManager"/>.
/// </summary>
public sealed class PirateTtsClientSystem : EntitySystem
{
    [Dependency] private readonly IPirateTtsManager _tts = default!;

    public void RequestPreview(string voiceId, int ratePct, int pitchHz)
    {
        _tts.RequestPreview(voiceId, ratePct, pitchHz);
    }
}
