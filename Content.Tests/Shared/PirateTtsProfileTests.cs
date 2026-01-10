// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Preferences;
using Content.Shared._Pirate.TTS;
using NUnit.Framework;
using Robust.Shared.Prototypes;

namespace Content.Tests.Shared;

[TestFixture]
public sealed class PirateTtsProfileTests
{
    [Test]
    public void CopyConstructorCopiesTtsFields()
    {
        ProtoId<PirateTtsVoicePrototype> voiceId = "PirateTtsJenny";

        var profile = new HumanoidCharacterProfile
        {
            TtsVoiceId = voiceId,
            TtsRatePct = 10,
            TtsPitchHz = 5,
        };

        var copy = new HumanoidCharacterProfile(profile);

        Assert.Multiple(() =>
        {
            Assert.That(copy.TtsVoiceId, Is.EqualTo(profile.TtsVoiceId));
            Assert.That(copy.TtsRatePct, Is.EqualTo(profile.TtsRatePct));
            Assert.That(copy.TtsPitchHz, Is.EqualTo(profile.TtsPitchHz));
        });
    }

    [Test]
    public void WithTtsMethodsDoNotMutateOriginal()
    {
        var original = new HumanoidCharacterProfile();

        var updated = original
            .WithTtsVoice("PirateTtsJenny")
            .WithTtsRatePct(10)
            .WithTtsPitchHz(5);

        Assert.Multiple(() =>
        {
            Assert.That(original.TtsVoiceId, Is.Null);
            Assert.That(original.TtsRatePct, Is.EqualTo(0));
            Assert.That(original.TtsPitchHz, Is.EqualTo(0));

            Assert.That(updated.TtsVoiceId?.ToString(), Is.EqualTo("PirateTtsJenny"));
            Assert.That(updated.TtsRatePct, Is.EqualTo(10));
            Assert.That(updated.TtsPitchHz, Is.EqualTo(5));
        });
    }

    [Test]
    public void MemberwiseEqualsIncludesTtsFields()
    {
        var baseProfile = new HumanoidCharacterProfile();

        var p1 = baseProfile
            .WithTtsVoice("PirateTtsJenny")
            .WithTtsRatePct(10)
            .WithTtsPitchHz(5);

        var p2 = new HumanoidCharacterProfile(p1);

        Assert.That(p1.MemberwiseEquals(p2), Is.True);

        Assert.That(p1.MemberwiseEquals(p2.WithTtsVoice("PirateTtsPolina")), Is.False);
        Assert.That(p1.MemberwiseEquals(p2.WithTtsRatePct(11)), Is.False);
        Assert.That(p1.MemberwiseEquals(p2.WithTtsPitchHz(6)), Is.False);
    }
}
