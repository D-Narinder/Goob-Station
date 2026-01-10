// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.TTS;

/// <summary>
/// Per-entity TTS settings applied from the character profile.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PirateTtsComponent : Component
{
    /// <summary>
    /// Selected TTS voice prototype. Null/empty disables TTS.
    /// </summary>
    [DataField("voice"), AutoNetworkedField]
    public ProtoId<PirateTtsVoicePrototype>? VoiceId;

    /// <summary>
    /// Speaking rate percent. Clamped to [0..45].
    /// </summary>
    [DataField("rate"), AutoNetworkedField]
    public int RatePct;

    /// <summary>
    /// Pitch offset in Hz. Clamped to [-50..50].
    /// </summary>
    [DataField("pitch"), AutoNetworkedField]
    public int PitchHz;
}
