// SPDX-FileCopyrightText: 2026 GoobBot <uristmchands@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Content.Pirate.Common.CCVar;
using Content.Server.Chat.Systems;
using Content.Shared._Pirate.TTS;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.TTS;

/// <summary>
/// Server-side Pirate TTS: converts in-world speech to chunked PCM audio and streams it to clients.
/// </summary>
public sealed class PirateTtsSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly INetManager _netManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    private ISawmill _sawmill = default!;

    private const int SampleRate = 48000;
    private const int Channels = 1;
    private const int BytesPerSample = 2; // s16le
    private const int FrameMs = 20;
    private const int FrameBytes = SampleRate / 1000 * FrameMs * Channels * BytesPerSample; // 1920

    private const int MaxMessageChars = 200;
    private static readonly TimeSpan SpeakCooldown = TimeSpan.FromMilliseconds(750);

    private readonly ConcurrentQueue<CompletedJob> _completed = new();
    private readonly List<ActiveStream> _streams = new();

    // Per-entity rate limiting.
    private readonly Dictionary<EntityUid, TimeSpan> _lastSpokeAt = new();

    // Simple in-memory cache.
    private readonly Dictionary<string, byte[]> _cache = new();
    private readonly Queue<string> _cacheOrder = new();
    private const int MaxCacheEntries = 256;

    public override void Initialize()
    {
        base.Initialize();

        _sawmill = Logger.GetSawmill("pirate_tts");

        _netManager.RegisterNetMessage<MsgPirateTtsAudio>();

        SubscribeLocalEvent<PirateTtsComponent, EntitySpokeEvent>(OnEntitySpoke);
        SubscribeNetworkEvent<RequestPirateTtsPreviewEvent>(OnPreviewRequest);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        while (_completed.TryDequeue(out var job))
        {
            if (job.PcmData == null || job.PcmData.Length == 0)
                continue;

            _streams.Add(new ActiveStream(job, _timing.CurTime));
        }

        if (_streams.Count == 0)
            return;

        var now = _timing.CurTime;

        for (var i = _streams.Count - 1; i >= 0; i--)
        {
            var stream = _streams[i];

            if (stream.NextSend > now)
                continue;

            // If this is an entity stream, ensure entity still exists.
            if (stream.SourceEntity.HasValue && (TerminatingOrDeleted(stream.SourceEntity.Value) || !EntityManager.EntityExists(stream.SourceEntity.Value)))
            {
                _streams.RemoveAt(i);
                continue;
            }

            // Catch up if the server tick is larger than a single frame.
            var sentAny = false;
            while (stream.NextSend <= now)
            {
                if (!TrySendFrame(ref stream))
                {
                    _streams.RemoveAt(i);
                    break;
                }

                sentAny = true;
                stream.NextSend += stream.FrameDuration;
            }

            if (sentAny)
                _streams[i] = stream;
        }
    }

    private void OnEntitySpoke(EntityUid uid, PirateTtsComponent comp, EntitySpokeEvent args)
    {
        if (!args.Language.SpeechOverride.RequireSpeech)
            return;

        if (comp.VoiceId is null)
            return;

        if (!_proto.TryIndex<PirateTtsVoicePrototype>(comp.VoiceId, out var voiceProto))
            return;

        var text = Sanitize(args.Message);
        if (string.IsNullOrWhiteSpace(text))
            return;

        // Basic spam prevention.
        if (_lastSpokeAt.TryGetValue(uid, out var last) && _timing.CurTime - last < SpeakCooldown)
            return;

        _lastSpokeAt[uid] = _timing.CurTime;

        var edgeVoice = voiceProto.EdgeVoice;
        var rate = Math.Clamp(comp.RatePct, 0, 45);
        var pitch = Math.Clamp(comp.PitchHz, -50, 50);
        var whisper = args.IsWhisper;

        var edgeTtsCommand = ResolveTool(_cfg.GetCVar(PirateCVars.TtsEdgeTtsCommand));
        var ffmpegCommand = ResolveTool(_cfg.GetCVar(PirateCVars.TtsFfmpegCommand));

        // Synthesis runs on a background thread. Do not touch EntityManager/IoC there.
        _ = Task.Run(async () =>
        {
            var pcm = await GetOrSynthesizeCachedAsync(edgeTtsCommand, ffmpegCommand, edgeVoice, rate, pitch, text).ConfigureAwait(false);
            if (pcm == null)
                return;

            _completed.Enqueue(new CompletedJob
            {
                SourceEntity = uid,
                TargetUser = null,
                PcmData = pcm,
                IsWhisper = whisper,
            });
        });
    }

    private void OnPreviewRequest(RequestPirateTtsPreviewEvent ev, EntitySessionEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(ev.VoiceId))
            return;

        if (!_proto.TryIndex<PirateTtsVoicePrototype>(ev.VoiceId, out var voiceProto))
            return;

        var rate = Math.Clamp(ev.RatePct, 0, 45);
        var pitch = Math.Clamp(ev.PitchHz, -50, 50);
        var edgeVoice = voiceProto.EdgeVoice;

        var edgeTtsCommand = ResolveTool(_cfg.GetCVar(PirateCVars.TtsEdgeTtsCommand));
        var ffmpegCommand = ResolveTool(_cfg.GetCVar(PirateCVars.TtsFfmpegCommand));

        // Keep the preview phrase fixed server-side to avoid arbitrary user text synthesis.
        var text = "TTS preview.";

        var userId = args.SenderSession.UserId;

        _ = Task.Run(async () =>
        {
            var pcm = await GetOrSynthesizeCachedAsync(edgeTtsCommand, ffmpegCommand, edgeVoice, rate, pitch, text).ConfigureAwait(false);
            if (pcm == null)
                return;

            _completed.Enqueue(new CompletedJob
            {
                SourceEntity = null,
                TargetUser = userId,
                PcmData = pcm,
                IsWhisper = false,
            });
        });
    }

    private bool TrySendFrame(ref ActiveStream stream)
    {
        var remaining = stream.PcmData.Length - stream.Offset;
        if (remaining <= 0)
            return false;

        var take = Math.Min(FrameBytes, remaining);
        // Ensure we don't split an odd number of bytes.
        if ((take & 1) == 1)
            take--;

        if (take <= 0)
            return false;

        var frame = new byte[take];
        Array.Copy(stream.PcmData, stream.Offset, frame, 0, take);
        stream.Offset += take;

        var msg = new MsgPirateTtsAudio
        {
            PcmData = frame,
            SourceEntity = stream.SourceEntity.HasValue ? GetNetEntity(stream.SourceEntity.Value) : null,
            IsWhisper = stream.IsWhisper,
        };

        if (stream.TargetUser.HasValue)
        {
            // Preview (single player)
            var session = _playerManager.GetSessionById(stream.TargetUser.Value);
            if (session?.Channel == null)
                return false;

            _netManager.ServerSendMessage(msg, session.Channel);
            return true;
        }

        if (stream.SourceEntity == null)
            return false;

        // In-world speech (PVS recipients)
        var filter = Filter.Pvs(stream.SourceEntity.Value);
        var channels = filter.Recipients
            .Select(s => s.Channel)
            .Where(c => c != null)
            .Select(c => c!)
            .ToList();

        if (channels.Count == 0)
            return true; // keep advancing; nobody currently in PVS

        _netManager.ServerSendToMany(msg, channels);
        return true;
    }

    private static string Sanitize(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return string.Empty;

        // ChatSystem already strips markup, but keep it safe for CLI args.
        var text = message.Replace("\n", " ").Replace("\r", " ");
        text = text.Replace("<", string.Empty).Replace(">", string.Empty);

        if (text.Length > MaxMessageChars)
            text = text[..MaxMessageChars];

        return text.Trim();
    }

    private static string ResolveTool(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return configured;

        // Absolute path: use as-is.
        if (Path.IsPathRooted(configured))
            return configured;

        // Relative paths: resolve against the server binary directory.
        if (configured.Contains('/') || configured.Contains('\\'))
            return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured));

        // Bare name: prefer colocated tool next to the server binary, otherwise fall back to PATH.
        var candidate = Path.Combine(AppContext.BaseDirectory, configured);
        return File.Exists(candidate) ? candidate : configured;
    }

    private async Task<byte[]?> GetOrSynthesizeCachedAsync(
        string edgeTtsCommand,
        string ffmpegCommand,
        string edgeVoice,
        int ratePct,
        int pitchHz,
        string text)
    {
        var cacheKey = ComputeCacheKey(edgeVoice, ratePct, pitchHz, text);
        lock (_cache)
        {
            if (_cache.TryGetValue(cacheKey, out var cached))
                return cached;
        }

        var pcm = await SynthesizePcmAsync(edgeTtsCommand, ffmpegCommand, edgeVoice, ratePct, pitchHz, text).ConfigureAwait(false);
        if (pcm == null)
            return null;

        lock (_cache)
        {
            if (_cache.ContainsKey(cacheKey))
                return pcm;

            _cache[cacheKey] = pcm;
            _cacheOrder.Enqueue(cacheKey);

            while (_cacheOrder.Count > MaxCacheEntries)
            {
                var old = _cacheOrder.Dequeue();
                _cache.Remove(old);
            }
        }

        return pcm;
    }

    private static string ComputeCacheKey(string edgeVoice, int ratePct, int pitchHz, string text)
    {
        var raw = $"{edgeVoice}|{ratePct}|{pitchHz}|{text}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes);
    }

    private async Task<byte[]?> SynthesizePcmAsync(
        string edgeTtsCommand,
        string ffmpegCommand,
        string edgeVoice,
        int ratePct,
        int pitchHz,
        string text)
    {
        // Uses external tooling: edge-tts (python) + ffmpeg.
        // These can be configured via CVars (see PirateCVars.TtsEdgeTtsCommand / TtsFfmpegCommand).

        var tmpDir = Path.Combine(Path.GetTempPath(), "goob_pirate_tts");
        Directory.CreateDirectory(tmpDir);

        var id = Guid.NewGuid().ToString("N");
        var mp3Path = Path.Combine(tmpDir, $"{id}.mp3");
        var pcmPath = Path.Combine(tmpDir, $"{id}.pcm");

        try
        {
            var (edgeExit, edgeErr) = await RunProcessAsync(
                fileName: edgeTtsCommand,
                args: BuildEdgeTtsArgs(edgeVoice, ratePct, pitchHz, text, mp3Path),
                timeout: TimeSpan.FromSeconds(10))
                .ConfigureAwait(false);

            if (edgeExit != 0)
            {
                _sawmill.Error($"edge-tts exited with code {edgeExit}: {edgeErr}");
                return null;
            }

            var (ffmpegExit, ffmpegErr) = await RunProcessAsync(
                fileName: ffmpegCommand,
                args: BuildFfmpegArgs(mp3Path, pcmPath),
                timeout: TimeSpan.FromSeconds(10))
                .ConfigureAwait(false);

            if (ffmpegExit != 0)
            {
                _sawmill.Error($"ffmpeg exited with code {ffmpegExit}: {ffmpegErr}");
                return null;
            }

            if (!File.Exists(pcmPath))
                return null;

            var pcm = await File.ReadAllBytesAsync(pcmPath).ConfigureAwait(false);
            if (pcm.Length == 0)
                return null;

            return pcm;
        }
        catch (Exception e)
        {
            _sawmill.Error($"TTS synthesis failed: {e}");
            return null;
        }
        finally
        {
            try { if (File.Exists(mp3Path)) File.Delete(mp3Path); } catch { /* ignore */ }
            try { if (File.Exists(pcmPath)) File.Delete(pcmPath); } catch { /* ignore */ }
        }
    }

    private static List<string> BuildEdgeTtsArgs(string edgeVoice, int ratePct, int pitchHz, string text, string mp3Path)
    {
        var rateArg = $"+{ratePct}%";
        var pitchArg = pitchHz >= 0 ? $"+{pitchHz}Hz" : $"{pitchHz}Hz";

        return new List<string>
        {
            "--voice", edgeVoice,
            "--rate", rateArg,
            "--pitch", pitchArg,
            "--text", text,
            "--write-media", mp3Path,
        };
    }

    private static List<string> BuildFfmpegArgs(string inputPath, string outputPath)
    {
        return new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-i", inputPath,
            "-ac", Channels.ToString(),
            "-ar", SampleRate.ToString(),
            "-f", "s16le",
            outputPath,
        };
    }

    private static async Task<(int ExitCode, string Stderr)> RunProcessAsync(string fileName, List<string> args, TimeSpan timeout)
    {
        using var proc = new Process();
        proc.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = false,
            CreateNoWindow = true,
        };

        foreach (var arg in args)
            proc.StartInfo.ArgumentList.Add(arg);

        proc.Start();

        var stderrTask = proc.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            return (-1, "");
        }

        var stderr = await stderrTask.ConfigureAwait(false);
        return (proc.ExitCode, stderr);
    }

    private readonly record struct CompletedJob
    {
        public EntityUid? SourceEntity { get; init; }
        public NetUserId? TargetUser { get; init; }
        public byte[]? PcmData { get; init; }
        public bool IsWhisper { get; init; }
    }

    private struct ActiveStream
    {
        public readonly EntityUid? SourceEntity;
        public readonly NetUserId? TargetUser;
        public readonly byte[] PcmData;
        public readonly bool IsWhisper;

        public int Offset;
        public TimeSpan NextSend;

        public readonly TimeSpan FrameDuration;

        public ActiveStream(CompletedJob job, TimeSpan now)
        {
            SourceEntity = job.SourceEntity;
            TargetUser = job.TargetUser;
            PcmData = job.PcmData!;
            IsWhisper = job.IsWhisper;

            Offset = 0;
            NextSend = now;
            FrameDuration = TimeSpan.FromMilliseconds(FrameMs);
        }
    }
}
