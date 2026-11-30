using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Concentus;
using Concentus.Enums;
using ControllerHub.Models;
using ControllerHub.Providers;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ControllerHub.Services
{
    public sealed record AudioDeviceOption(string Id, string Name, int Channels);

    /// <summary>
    /// Handles DualSense 1 kHz hardware sine-wave test, USB 4-channel WASAPI audio + haptic routing,
    /// DualSense Bluetooth 0x36 Opus + haptic PCM streaming, and Xbox 3.5mm headphone testing.
    /// </summary>
    public sealed class ControllerAudioService : IDisposable
    {
        private const int OpusFrameBytes = 200;
        private const int HapticFrameBytes = 64;
        private const int Report36Length = 398;

        private readonly SonyHidProvider _sony;
        private WasapiOut? _wasapiOut;
        private CancellationTokenSource? _btCts;
        private string? _activeDeviceKey;

        public bool IsPlaying { get; private set; }
        public string StatusText { get; private set; } = "Ready";

        public event Action? StateChanged;

        public ControllerAudioService(SonyHidProvider sony)
        {
            _sony = sony;
        }

        public static IReadOnlyList<AudioDeviceOption> GetActiveRenderDevices()
        {
            var list = new List<AudioDeviceOption>();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    int channels = 2;
                    try { channels = dev.AudioClient.MixFormat.Channels; } catch { }
                    list.Add(new AudioDeviceOption(dev.ID, dev.FriendlyName, channels));
                }
            }
            catch { }
            return list;
        }

        public static AudioDeviceOption? FindMatchingControllerAudioDevice(ControllerSnapshot snap)
        {
            var devices = GetActiveRenderDevices();
            if (snap.IsSony)
            {
                // DualSense USB exposes a 4-channel "Wireless Controller" / "DualSense" endpoint.
                return devices.FirstOrDefault(d =>
                           d.Channels >= 4 &&
                           (d.Name.Contains("DualSense", StringComparison.OrdinalIgnoreCase) ||
                            d.Name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase)))
                       ?? devices.FirstOrDefault(d =>
                           d.Name.Contains("DualSense", StringComparison.OrdinalIgnoreCase) ||
                           d.Name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase));
            }

            if (snap.IsXbox)
            {
                return devices.FirstOrDefault(d =>
                    d.Name.Contains("Xbox", StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Contains("Headset Earphone", StringComparison.OrdinalIgnoreCase));
            }

            return null;
        }

        public void StartHardwareTone(ControllerSnapshot snap, AudioRoutingTarget target)
        {
            if (!snap.IsDualSense) return;
            _sony.ControlWaveOut(snap.DeviceKey, true, target);
            StatusText = $"Playing 1 kHz hardware tone ({target})";
            StateChanged?.Invoke();
        }

        public void StopHardwareTone(ControllerSnapshot snap, AudioRoutingTarget target)
        {
            if (!snap.IsDualSense) return;
            _sony.ControlWaveOut(snap.DeviceKey, false, target);
            StatusText = "Ready";
            StateChanged?.Invoke();
        }

        public async Task StartPlaybackAsync(
            ControllerSnapshot snap,
            string? filePath,
            string? selectedAudioDeviceId,
            AudioRoutingTarget target,
            bool audioEnabled,
            bool hapticEnabled,
            int volumePercent,
            double hapticGain,
            ControllerOutputCommand currentOutput)
        {
            StopPlayback();
            _activeDeviceKey = snap.DeviceKey;

            if (snap.IsXbox && snap.Connection == ConnectionKind.Bluetooth)
            {
                StatusText = "Headphone jack audio is unavailable over Bluetooth on Xbox controllers. Connect via USB or Xbox Wireless Adapter.";
                StateChanged?.Invoke();
                return;
            }

            // DualSense over Bluetooth uses HID Report 0x36 (Opus + 3 kHz haptic PCM)
            if (snap.IsDualSense && snap.Connection == ConnectionKind.Bluetooth)
            {
                await StartDualSenseBluetoothStreamAsync(
                    snap.DeviceKey,
                    filePath,
                    target,
                    audioEnabled,
                    hapticEnabled,
                    volumePercent,
                    hapticGain);
                return;
            }

            // USB audio routing (DualSense quadraphonic or Xbox 3.5mm stereo)
            MMDevice? mmDevice = null;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                if (!string.IsNullOrWhiteSpace(selectedAudioDeviceId))
                {
                    mmDevice = enumerator.GetDevice(selectedAudioDeviceId);
                }
                else
                {
                    var match = FindMatchingControllerAudioDevice(snap);
                    if (match != null)
                        mmDevice = enumerator.GetDevice(match.Id);
                }
            }
            catch { }

            if (mmDevice == null)
            {
                StatusText = snap.IsXbox
                    ? "No Xbox headset audio endpoint found. Plug a 3.5mm headset into the controller (USB or Wireless Adapter)."
                    : "DualSense USB audio endpoint not found. Check Windows Sound devices or connect via USB.";
                StateChanged?.Invoke();
                return;
            }

            if (snap.IsDualSense)
            {
                byte devVol = (byte)Math.Clamp(volumePercent * 1.0, 0, 100);
                _sony.SendOutput(snap.DeviceKey, new ControllerOutputCommand
                {
                    LeftMotor = currentOutput.LeftMotor,
                    RightMotor = currentOutput.RightMotor,
                    LightbarR = currentOutput.LightbarR,
                    LightbarG = currentOutput.LightbarG,
                    LightbarB = currentOutput.LightbarB,
                    LeftTriggerMode = currentOutput.LeftTriggerMode,
                    RightTriggerMode = currentOutput.RightTriggerMode,
                    ApplyAudioSettings = true,
                    AudioTarget = target,
                    SpeakerVolume = target == AudioRoutingTarget.Speaker && audioEnabled ? devVol : (byte)0,
                    HeadphoneVolume = target == AudioRoutingTarget.Headphone && audioEnabled ? devVol : (byte)0
                });
                await Task.Delay(25);
            }

            try
            {
                WaveFormat mixFormat = mmDevice.AudioClient.MixFormat;
                int targetRate = mixFormat.SampleRate > 0 ? mixFormat.SampleRate : 48000;
                ISampleProvider source = CreateSampleProvider(filePath, targetRate);

                IWaveProvider waveProvider = new MixFormatWaveProvider(
                    source,
                    mixFormat,
                    dualSenseQuadHaptics: snap.IsDualSense && mixFormat.Channels >= 4,
                    audioEnabled: audioEnabled,
                    hapticEnabled: hapticEnabled,
                    audioGain: audioEnabled ? volumePercent / 100f : 0f,
                    hapticGain: (float)hapticGain);

                _wasapiOut = new WasapiOut(mmDevice, AudioClientShareMode.Shared, useEventSync: true, latency: 40);
                _wasapiOut.PlaybackStopped += (_, _) =>
                {
                    IsPlaying = false;
                    StatusText = "Playback finished";
                    StateChanged?.Invoke();
                };
                _wasapiOut.Init(waveProvider);
                _wasapiOut.Play();

                IsPlaying = true;
                StatusText = snap.IsDualSense
                    ? $"USB {(audioEnabled ? target.ToString() : "Muted")} + {(hapticEnabled ? "Haptics ON" : "Haptics OFF")} ({mmDevice.FriendlyName})"
                    : $"Playing to {mmDevice.FriendlyName}";
                StateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                StopPlayback();
                StatusText = $"Audio error: {ex.Message}";
                StateChanged?.Invoke();
            }
        }

        private async Task StartDualSenseBluetoothStreamAsync(
            string deviceKey,
            string? filePath,
            AudioRoutingTarget target,
            bool audioEnabled,
            bool hapticEnabled,
            int volumePercent,
            double hapticGain)
        {
            StatusText = "Encoding Bluetooth Opus & Haptic stream...";
            StateChanged?.Invoke();

            _btCts = new CancellationTokenSource();
            var ct = _btCts.Token;

            try
            {
                var (opusFrames, hapticFrames) = await Task.Run(() => EncodeForBluetooth(filePath, hapticGain), ct);
                var silentOpus = await Task.Run(EncodeSilentOpusFrame, ct);
                var emptyHaptic = new byte[HapticFrameBytes];

                IsPlaying = true;
                StatusText = $"BT 0x36 Stream · {(audioEnabled ? target.ToString() : "Audio Off")} + {(hapticEnabled ? "Haptics On" : "Haptics Off")}";
                StateChanged?.Invoke();

                _ = Task.Run(async () =>
                {
                    const double frameSeconds = 480.0 / 45000.0; // ~10.667ms per packet
                    var sw = Stopwatch.StartNew();
                    byte seq = 0;
                    byte frameCounter = 0;
                    int totalFrames = Math.Max(opusFrames.Count, hapticFrames.Count);
                    byte devVol = (byte)Math.Clamp(volumePercent * 1.27, 0, 127);

                    for (int i = 0; i < totalFrames && !ct.IsCancellationRequested; i++)
                    {
                        double targetMs = (i + 1) * frameSeconds * 1000.0;
                        while (!ct.IsCancellationRequested && sw.Elapsed.TotalMilliseconds < targetMs)
                            await Task.Delay(1, ct);

                        var opus = audioEnabled && i < opusFrames.Count ? opusFrames[i] : silentOpus;
                        var haptic = hapticEnabled && i < hapticFrames.Count ? hapticFrames[i] : emptyHaptic;

                        var report = BuildReport36(opus, haptic, seq, frameCounter, target, devVol);
                        _sony.SendRawReport(deviceKey, report);

                        seq = (byte)((seq + 1) & 0x0F);
                        frameCounter = (byte)((frameCounter + 1) & 0xFF);
                    }

                    IsPlaying = false;
                    StatusText = "Bluetooth stream finished";
                    StateChanged?.Invoke();
                }, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                StopPlayback();
                StatusText = $"BT stream error: {ex.Message}";
                StateChanged?.Invoke();
            }
        }

        private static (List<byte[]> OpusFrames, List<byte[]> HapticFrames) EncodeForBluetooth(string? filePath, double hapticGain)
        {
            // Resample to 45kHz while encoding as 48kHz nominal CELT (matches DualSense BT clock consumption)
            var audioSamples45k = ReadAllStereoSamples(filePath, 45000);
            var opusFrames = new List<byte[]>();

            var encoder = OpusCodecFactory.CreateEncoder(48000, 2, OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY);
            encoder.Bitrate = 160000;
            encoder.UseVBR = false;
            encoder.ForceMode = OpusMode.MODE_CELT_ONLY;
            encoder.Complexity = 1;

            const int samplesPer10Ms = 480;
            var pcm = new short[samplesPer10Ms * 2];
            var encoded = new byte[OpusFrameBytes];

            for (int pos = 0; pos + samplesPer10Ms * 2 <= audioSamples45k.Length; pos += samplesPer10Ms * 2)
            {
                for (int j = 0; j < pcm.Length; j++)
                    pcm[j] = (short)Math.Clamp(audioSamples45k[pos + j] * 32767f, -32768f, 32767f);

                Array.Clear(encoded, 0, encoded.Length);
                int len = encoder.Encode(pcm.AsSpan(), samplesPer10Ms, encoded.AsSpan(), encoded.Length);
                var frame = new byte[OpusFrameBytes];
                Array.Copy(encoded, 0, frame, 0, Math.Min(len, OpusFrameBytes));
                opusFrames.Add(frame);
            }

            // Resample to 3000Hz for 64-byte stereo int8 haptic PCM blocks (32 stereo samples/frame)
            var hapticSamples = ReadAllStereoSamples(filePath, 3000);
            var hapticFrames = new List<byte[]>();
            for (int pos = 0; pos < hapticSamples.Length; pos += 64)
            {
                var block = new byte[HapticFrameBytes];
                for (int j = 0; j < 64 && pos + j < hapticSamples.Length; j++)
                {
                    int val = (int)Math.Round(Math.Clamp(hapticSamples[pos + j] * hapticGain, -1.0, 1.0) * 127.0);
                    block[j] = (byte)(sbyte)val;
                }
                hapticFrames.Add(block);
            }

            return (opusFrames, hapticFrames);
        }

        private static byte[] EncodeSilentOpusFrame()
        {
            var encoder = OpusCodecFactory.CreateEncoder(48000, 2, OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY);
            encoder.Bitrate = 160000;
            encoder.UseVBR = false;
            encoder.ForceMode = OpusMode.MODE_CELT_ONLY;
            var pcm = new short[480 * 2];
            var outBuf = new byte[OpusFrameBytes];
            encoder.Encode(pcm.AsSpan(), 480, outBuf.AsSpan(), outBuf.Length);
            return outBuf;
        }

        private static byte[] BuildReport36(
            byte[] opusFrame,
            byte[] hapticFrame,
            byte seq,
            byte frameCounter,
            AudioRoutingTarget target,
            byte volume)
        {
            var full = new byte[Report36Length];
            full[0] = 0x36;

            // Payload starts at full[1] (offset = WebHID payload + 1)
            full[1] = (byte)((seq & 0x0F) << 4);
            full[2] = 0x90;
            full[3] = 0x3F;
            if (target == AudioRoutingTarget.Headphone)
            {
                full[4] = 0x90;
                full[8] = volume;
            }
            else
            {
                full[4] = 0xA0;
                full[9] = volume;
            }
            full[5] = 0x00;
            full[11] = 0x09;

            // Audio sub-packet
            full[67] = 0x91;
            full[68] = 0x07;
            full[69] = 0xFE;
            full[70] = 0x40;
            full[71] = 0x40;
            full[72] = 0x40;
            full[73] = 0x40;
            full[74] = 0x40;
            full[75] = frameCounter;
            full[76] = target == AudioRoutingTarget.Headphone ? (byte)0x96 : (byte)0x93;
            full[77] = 0xC8;
            Array.Copy(opusFrame, 0, full, 78, OpusFrameBytes);

            // Haptic sub-packet
            full[278] = 0x92;
            full[279] = 0x40;
            Array.Copy(hapticFrame, 0, full, 280, HapticFrameBytes);

            SonyCrc32.FillBluetoothOutputChecksum(full);
            return full;
        }

        private static ISampleProvider CreateSampleProvider(string? filePath, int targetSampleRate)
        {
            ISampleProvider raw;
            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
            {
                raw = new AudioFileReader(filePath);
            }
            else
            {
                // Built-in 6-second melodic/bass haptic test sweep when no file is selected
                var sig = new SignalGenerator(targetSampleRate, 2)
                {
                    Gain = 0.35,
                    Frequency = 110,
                    FrequencyEnd = 520,
                    SweepLengthSecs = 3.0,
                    Type = SignalGeneratorType.Sweep
                };
                raw = sig.Take(TimeSpan.FromSeconds(6));
            }

            if (raw.WaveFormat.Channels == 1)
                raw = new MonoToStereoSampleProvider(raw);

            if (raw.WaveFormat.SampleRate != targetSampleRate)
                raw = new WdlResamplingSampleProvider(raw, targetSampleRate);

            return raw;
        }

        private static float[] ReadAllStereoSamples(string? filePath, int sampleRate)
        {
            var provider = CreateSampleProvider(filePath, sampleRate);
            var chunks = new List<float>();
            var buf = new float[sampleRate * 2];
            int maxSamples = sampleRate * 2 * 180; // Cap at 3 minutes for BT pre-encode safety

            int read;
            while ((read = provider.Read(buf, 0, buf.Length)) > 0 && chunks.Count < maxSamples)
            {
                for (int i = 0; i < read; i++)
                    chunks.Add(buf[i]);
            }

            if (provider is IDisposable disp)
                disp.Dispose();

            return chunks.ToArray();
        }

        public void StopPlayback()
        {
            _btCts?.Cancel();
            _btCts?.Dispose();
            _btCts = null;

            if (_wasapiOut != null)
            {
                try { _wasapiOut.Stop(); } catch { }
                _wasapiOut.Dispose();
                _wasapiOut = null;
            }

            if (IsPlaying)
            {
                IsPlaying = false;
                StatusText = "Stopped";
                StateChanged?.Invoke();
            }
        }

        public void Dispose()
        {
            StopPlayback();
            _activeDeviceKey = null;
        }

        /// <summary>
        /// Writes audio (channels 0/1) and optional DualSense voice-coil haptics (channels 2/3)
        /// directly in the endpoint's exact WASAPI MixFormat (WaveFormatExtensible / IEEE Float / PCM),
        /// preventing shared-mode E_INVALIDARG channel-mask mismatches.
        /// </summary>
        private sealed class MixFormatWaveProvider : IWaveProvider
        {
            // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT GUID
            private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

            private readonly ISampleProvider _source;
            private readonly bool _dualSenseQuadHaptics;
            private readonly bool _audioEnabled;
            private readonly bool _hapticEnabled;
            private readonly float _audioGain;
            private readonly float _hapticGain;
            private readonly int _channels;
            private readonly int _bytesPerSample;
            private readonly bool _isFloat;
            private float[] _stereoBuf = Array.Empty<float>();

            public MixFormatWaveProvider(
                ISampleProvider source,
                WaveFormat mixFormat,
                bool dualSenseQuadHaptics,
                bool audioEnabled,
                bool hapticEnabled,
                float audioGain,
                float hapticGain)
            {
                _source = source;
                WaveFormat = mixFormat;
                _dualSenseQuadHaptics = dualSenseQuadHaptics;
                _audioEnabled = audioEnabled;
                _hapticEnabled = hapticEnabled;
                _audioGain = audioGain;
                _hapticGain = hapticGain;
                _channels = Math.Max(1, mixFormat.Channels);
                _bytesPerSample = Math.Max(2, mixFormat.BitsPerSample / 8);

                _isFloat = mixFormat.Encoding == WaveFormatEncoding.IeeeFloat ||
                           (mixFormat is WaveFormatExtensible ext &&
                            ext.SubFormat == IeeeFloatSubFormat);
            }

            public WaveFormat WaveFormat { get; }

            public int Read(byte[] buffer, int offset, int count)
            {
                int blockAlign = _channels * _bytesPerSample;
                int framesRequested = count / blockAlign;
                if (framesRequested <= 0)
                    return 0;

                int stereoNeeded = framesRequested * 2;
                if (_stereoBuf.Length < stereoNeeded)
                    _stereoBuf = new float[stereoNeeded];

                int stereoRead = _source.Read(_stereoBuf, 0, stereoNeeded);
                int framesRead = stereoRead / 2;
                if (framesRead <= 0)
                    return 0;

                int writePos = offset;
                for (int f = 0; f < framesRead; f++)
                {
                    float l = _stereoBuf[f * 2];
                    float r = _stereoBuf[f * 2 + 1];

                    for (int ch = 0; ch < _channels; ch++)
                    {
                        float sample;
                        if (_dualSenseQuadHaptics)
                        {
                            sample = ch switch
                            {
                                0 => _audioEnabled ? l : 0f,
                                1 => _audioEnabled ? r : 0f,
                                2 => _hapticEnabled ? Math.Clamp(l * _hapticGain, -1f, 1f) : 0f,
                                3 => _hapticEnabled ? Math.Clamp(r * _hapticGain, -1f, 1f) : 0f,
                                _ => 0f
                            };
                        }
                        else
                        {
                            sample = ch switch
                            {
                                0 => l * _audioGain,
                                1 => r * _audioGain,
                                _ => 0f
                            };
                        }

                        WriteSample(buffer, writePos, Math.Clamp(sample, -1f, 1f));
                        writePos += _bytesPerSample;
                    }
                }

                return framesRead * blockAlign;
            }

            private void WriteSample(byte[] buffer, int pos, float sample)
            {
                if (_isFloat && _bytesPerSample == 4)
                {
                    BitConverter.TryWriteBytes(buffer.AsSpan(pos, 4), sample);
                }
                else if (_bytesPerSample == 2)
                {
                    short s16 = (short)Math.Clamp(sample * 32767f, -32768f, 32767f);
                    BitConverter.TryWriteBytes(buffer.AsSpan(pos, 2), s16);
                }
                else if (_bytesPerSample == 3)
                {
                    int s24 = (int)Math.Clamp(sample * 8388607f, -8388608f, 8388607f);
                    buffer[pos] = (byte)(s24 & 0xFF);
                    buffer[pos + 1] = (byte)((s24 >> 8) & 0xFF);
                    buffer[pos + 2] = (byte)((s24 >> 16) & 0xFF);
                }
                else if (_bytesPerSample == 4)
                {
                    int s32 = (int)Math.Clamp(sample * 2147483647.0, int.MinValue, int.MaxValue);
                    BitConverter.TryWriteBytes(buffer.AsSpan(pos, 4), s32);
                }
            }
        }
    }
}
