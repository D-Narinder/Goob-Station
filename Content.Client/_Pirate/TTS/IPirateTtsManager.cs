// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Client._Pirate.TTS;

public interface IPirateTtsManager
{
    void Initialize();
    void Shutdown();
    void Update();

    void RequestPreview(string voiceId, int ratePct, int pitchHz);
}
