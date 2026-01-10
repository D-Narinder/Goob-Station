// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Humanoid;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.TTS;

/// <summary>
/// Prototype representing an available Edge TTS voice.
/// </summary>
[Prototype("pirateTtsVoice")]
public sealed class PirateTtsVoicePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; } = default!;

    /// <summary>
    /// Localization key (preferred) or a fallback display name.
    /// </summary>
    [DataField("name")]
    public string Name { get; } = string.Empty;

    /// <summary>
    /// Edge voice identifier, e.g. "uk-UA-PolinaNeural".
    /// </summary>
    [DataField("edgeVoice", required: true)]
    public string EdgeVoice { get; } = string.Empty;

    /// <summary>
    /// Optional sex filter for character editor.
    /// </summary>
    [DataField("sex")]
    public Sex? Sex { get; } = null;

    /// <summary>
    /// Whether this voice is selectable in the character editor.
    /// </summary>
    [DataField("roundStart")]
    public bool RoundStart { get; } = true;
}
