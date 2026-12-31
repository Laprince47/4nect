using FourNect.Core.Models;

namespace FourNect.Core.Audio;

public sealed class AudioAnalysisFrame
{
    public const int BandCount = 32;

    public float[] Spectrum32 { get; init; } = new float[BandCount];
    public float Bass { get; init; }
    public float Mid { get; init; }
    public float High { get; init; }
    public float OverallLevel { get; init; }
    public bool IsBeat { get; init; }
    public bool IsKickBeat { get; init; }
    public bool IsSnareBeat { get; init; }
    public float BeatIntensity { get; init; }
    public float BeatPulse { get; init; }
    public float KickPulse { get; init; }
    public float SnarePulse { get; init; }
    public int EstimatedBpm { get; init; }
    public bool IsActiveAudio { get; init; }

    public static AudioAnalysisFrame CreateSilent() => new();

    public AudioAnalysisFrame Clone()
    {
        float[] copy = new float[BandCount];
        Array.Copy(Spectrum32, copy, BandCount);
        return new AudioAnalysisFrame
        {
            Spectrum32 = copy,
            Bass = Bass,
            Mid = Mid,
            High = High,
            OverallLevel = OverallLevel,
            IsBeat = IsBeat,
            IsKickBeat = IsKickBeat,
            IsSnareBeat = IsSnareBeat,
            BeatIntensity = BeatIntensity,
            BeatPulse = BeatPulse,
            KickPulse = KickPulse,
            SnarePulse = SnarePulse,
            EstimatedBpm = EstimatedBpm,
            IsActiveAudio = IsActiveAudio
        };
    }
}

public sealed class FftAnalyzer
{
    public const int FftSize = 2048;
    public const float AgcNoiseFloor = 0.0008f;
    private const int HalfFft = FftSize / 2;
    private const int SpectrumBands = AudioAnalysisFrame.BandCount;
    private const int FluxHistorySize = 48;
    private const int BeatIntervalHistorySize = 8;
    private const double MinBeatCooldownSeconds = 0.165;

    private readonly object _lock = new();
    private readonly float[] _ringBuffer = new float[FftSize];
    private int _writeIndex;
    private int _filledCount;
    private int _sampleRate = 48000;

    private readonly float[] _window = new float[FftSize];
    private readonly float[] _real = new float[FftSize];
    private readonly float[] _imag = new float[FftSize];
    private readonly float[] _magnitudes = new float[HalfFft];
    private readonly float[] _logMagnitudes = new float[HalfFft];
    private readonly float[] _prevLogMagnitudes = new float[HalfFft];
    private bool _hasPrevLogFrame;

    private readonly float[] _rawBands = new float[SpectrumBands];
    private readonly float[] _smoothBands = new float[SpectrumBands];
    private float _smoothBass;
    private float _smoothMid;
    private float _smoothHigh;
    private float _smoothOverall;
    private float _beatIntensity;
    private float _beatPulse;
    private float _kickPulse;
    private float _snarePulse;
    private float _agcGain = 1.0f;
    private float _agcPeakCeiling = AgcNoiseFloor;
    private bool _hasAgcCeiling;
    private float _rmsRef = 0.01f;

    public float CurrentAgcGain
    {
        get
        {
            lock (_lock)
                return _agcGain;
        }
    }

    private readonly float[] _fluxHistory = new float[FluxHistorySize];
    private int _fluxHistoryIndex;
    private int _fluxHistoryCount;
    private float _prevCombinedFlux;

    private readonly double[] _beatIntervals = new double[BeatIntervalHistorySize];
    private int _beatIntervalIndex;
    private int _beatIntervalCount;
    private int _estimatedBpm;

    private double _virtualTimeSeconds;
    private double _lastBeatTimeSeconds = -10.0;
    private bool _pendingBeat;
    private bool _pendingKickBeat;
    private bool _pendingSnareBeat;
    private bool _isActiveAudio;

    public FftAnalyzer()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _window[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1))));
        }
    }

    public AudioAnalysisFrame PushSamples(ReadOnlySpan<float> monoSamples, int sampleRate, AudioSyncSettings? settings = null)
    {
        if (monoSamples.IsEmpty)
            return GetLatestFrame();

        lock (_lock)
        {
            _sampleRate = sampleRate > 8000 ? sampleRate : 48000;
            for (int i = 0; i < monoSamples.Length; i++)
            {
                float s = monoSamples[i];
                if (float.IsNaN(s) || float.IsInfinity(s))
                    s = 0f;
                _ringBuffer[_writeIndex] = s;
                _writeIndex = (_writeIndex + 1) % FftSize;
                if (_filledCount < FftSize) _filledCount++;
            }

            double deltaSeconds = Math.Clamp((double)monoSamples.Length / _sampleRate, 0.001, 0.2);
            _virtualTimeSeconds += deltaSeconds;

            return ComputeFftLocked(settings, deltaSeconds);
        }
    }

    public AudioAnalysisFrame DecayOnSilence(double deltaSeconds, AudioSyncSettings? settings = null)
    {
        lock (_lock)
        {
            double dt = Math.Clamp(deltaSeconds, 0.0, 0.5);
            double beatDecay = Math.Clamp(settings?.BeatDecay ?? 0.45, 0.05, 1.0);
            float specDecay = (float)Math.Exp(-dt * 6.5);
            float pulseDecayRate = (float)(18.0 - 13.5 * beatDecay);
            float pulseDecay = (float)Math.Exp(-dt * pulseDecayRate);

            for (int i = 0; i < SpectrumBands; i++)
                _smoothBands[i] *= specDecay;

            _smoothBass *= specDecay;
            _smoothMid *= specDecay;
            _smoothHigh *= specDecay;
            _smoothOverall *= specDecay;
            _beatIntensity *= pulseDecay;
            _beatPulse *= pulseDecay;
            _kickPulse *= pulseDecay;
            _snarePulse *= pulseDecay;
            _pendingBeat = false;
            _pendingKickBeat = false;
            _pendingSnareBeat = false;
            _hasPrevLogFrame = false;
            _prevCombinedFlux = 0f;

            if (_smoothOverall < 0.005f && _beatPulse < 0.008f)
            {
                Array.Clear(_smoothBands);
                _smoothBass = 0f;
                _smoothMid = 0f;
                _smoothHigh = 0f;
                _smoothOverall = 0f;
                _beatIntensity = 0f;
                _beatPulse = 0f;
                _kickPulse = 0f;
                _snarePulse = 0f;
                _isActiveAudio = false;
                _hasAgcCeiling = false;
                _agcPeakCeiling = AgcNoiseFloor;
                _agcGain = 1.0f;
            }

            if (_virtualTimeSeconds - _lastBeatTimeSeconds > 3.5)
            {
                _estimatedBpm = 0;
            }

            return BuildSnapshotLocked();
        }
    }

    public AudioAnalysisFrame GetLatestFrame()
    {
        lock (_lock)
        {
            var frame = BuildSnapshotLocked();
            _pendingBeat = false;
            _pendingKickBeat = false;
            _pendingSnareBeat = false;
            return frame;
        }
    }

    private AudioAnalysisFrame ComputeFftLocked(AudioSyncSettings? settings, double deltaSeconds)
    {
        double sensitivity = settings?.Sensitivity ?? 1.2;
        bool autoGain = settings?.AutoGain ?? true;
        double smoothing = Math.Clamp(settings?.Smoothing ?? 0.35, 0.05, 0.92);
        double beatSensitivity = Math.Clamp(settings?.BeatSensitivity ?? 0.60, 0.10, 1.00);
        double beatDecay = Math.Clamp(settings?.BeatDecay ?? 0.45, 0.05, 1.00);

        // Copy ring buffer in chronological order with Hann window
        double rmsAcc = 0.0;
        for (int i = 0; i < FftSize; i++)
        {
            int idx = (_writeIndex + i) % FftSize;
            float sample = _ringBuffer[idx];
            rmsAcc += sample * sample;
            _real[i] = sample * _window[i];
            _imag[i] = 0f;
        }

        double rms = Math.Sqrt(rmsAcc / FftSize);
        bool hasSignal = rms > AgcNoiseFloor * 0.5; // Ignore sub-noise-floor line hiss so AGC never amplifies silence

        // Track rolling RMS reference so beat flux is independent of player volume
        if (hasSignal)
        {
            float rmsF = (float)rms;
            float rmsRate = rmsF > _rmsRef ? 0.15f : 0.015f;
            _rmsRef = Math.Max(0.0004f, _rmsRef + (rmsF - _rmsRef) * rmsRate);
        }

        Radix2Fft(_real, _imag);

        float invScale = 2.0f / (FftSize * 0.5f); // compensate Hann window coherent gain
        float invRms = 1.0f / Math.Max(0.0004f, _rmsRef);
        for (int i = 0; i < HalfFft; i++)
        {
            float re = _real[i];
            float im = _imag[i];
            float mag = MathF.Sqrt(re * re + im * im) * invScale;
            _magnitudes[i] = mag;
            _logMagnitudes[i] = hasSignal ? MathF.Log(1f + 35f * (mag * invRms)) : 0f;
        }

        double freqPerBin = (double)_sampleRate / FftSize;

        // 32 log-spaced bands from 20 Hz to min(16000 Hz, Nyquist) for visual spectrum display
        double minFreq = 20.0;
        double maxFreq = Math.Min(16000.0, _sampleRate * 0.48);
        double logRatio = Math.Log(maxFreq / minFreq);

        float framePeak = 0f;
        for (int b = 0; b < SpectrumBands; b++)
        {
            double fStart = minFreq * Math.Exp(logRatio * b / SpectrumBands);
            double fEnd = minFreq * Math.Exp(logRatio * (b + 1) / SpectrumBands);

            int binStart = Math.Clamp((int)Math.Floor(fStart / freqPerBin), 1, HalfFft - 1);
            int binEnd = Math.Clamp((int)Math.Ceiling(fEnd / freqPerBin), binStart + 1, HalfFft);

            float maxMag = 0f;
            float sumMag = 0f;
            int count = binEnd - binStart;
            for (int k = binStart; k < binEnd; k++)
            {
                float m = _magnitudes[k];
                if (m > maxMag) maxMag = m;
                sumMag += m;
            }

            float bandVal = 0.7f * maxMag + 0.3f * (sumMag / Math.Max(1, count));
            float tilt = 1.0f + (b / (float)SpectrumBands) * 0.55f;
            bandVal *= tilt;

            _rawBands[b] = bandVal;
            if (bandVal > framePeak) framePeak = bandVal;
        }

        // Compute raw band energies for visual meters
        float rawBass = ComputeRangeEnergy(20.0, 160.0, freqPerBin, HalfFft);
        float rawMid = ComputeRangeEnergy(160.0, 2000.0, freqPerBin, HalfFft);
        float rawHigh = ComputeRangeEnergy(2000.0, 12000.0, freqPerBin, HalfFft);

        // Adaptive dt-aware Auto-Gain (AGC) with explicit noise floor protection:
        // - Fast upward ceiling expansion (tau = 0.08s) when a loud transient hits
        // - Slow downward relaxation (tau = 2.2s) when volume drops (e.g. quiet 15% Spotify)
        // - Never boosts sub-AgcNoiseFloor silence/hiss into fake energy
        float reference = Math.Max(framePeak, Math.Max(rawBass, Math.Max(rawMid, rawHigh)));
        bool aboveNoiseFloor = hasSignal && reference > AgcNoiseFloor;
        float gain;
        if (autoGain && aboveNoiseFloor)
        {
            if (!_hasAgcCeiling)
            {
                _agcPeakCeiling = Math.Max(AgcNoiseFloor, reference);
                _hasAgcCeiling = true;
            }
            else
            {
                double tauAgc = reference > _agcPeakCeiling ? 0.08 : 2.2;
                float agcAlpha = (float)Math.Clamp(1.0 - Math.Exp(-deltaSeconds / tauAgc), 0.005, 0.85);
                _agcPeakCeiling = Math.Max(AgcNoiseFloor, _agcPeakCeiling + (reference - _agcPeakCeiling) * agcAlpha);
            }

            float targetPeak = 0.85f;
            float desiredGain = Math.Clamp(targetPeak / Math.Max(_agcPeakCeiling, AgcNoiseFloor), 0.35f, 22.0f);
            float gainAlpha = desiredGain < _agcGain ? 0.45f : 0.14f;
            _agcGain += (desiredGain - _agcGain) * gainAlpha;
            gain = _agcGain * (float)sensitivity;
        }
        else if (autoGain)
        {
            // Sub-floor signal: gently relax gain back to neutral without amplifying noise
            _agcGain += (1.0f - _agcGain) * 0.08f;
            gain = 1.0f;
        }
        else
        {
            _agcGain += (1.0f - _agcGain) * 0.05f;
            gain = (float)sensitivity * 2.2f;
        }

        // Smooth noise-floor gate so signals below AgcNoiseFloor stay silent even with AutoGain
        float signalGate = !hasSignal
            ? 0f
            : (autoGain
                ? Math.Clamp((reference - AgcNoiseFloor * 0.6f) / (AgcNoiseFloor * 0.6f), 0f, 1f)
                : 1f);

        float normBass = hasSignal ? Math.Clamp(rawBass * gain * signalGate, 0f, 1f) : 0f;
        float normMid = hasSignal ? Math.Clamp(rawMid * gain * signalGate, 0f, 1f) : 0f;
        float normHigh = hasSignal ? Math.Clamp(rawHigh * gain * signalGate, 0f, 1f) : 0f;
        float normOverall = hasSignal
            ? Math.Clamp(Math.Max(normBass * 0.5f + normMid * 0.35f + normHigh * 0.15f, Math.Max(normBass, Math.Max(normMid, normHigh)) * 0.85f), 0f, 1f)
            : 0f;

        // Volume-Independent Log-Spectral Flux Beat Detection
        bool bassOnlyMode = settings?.FeelPreset == MusicFeelPreset.BassHeavy;
        float kickFlux = 0f;
        float snareFlux = 0f;
        if (_hasPrevLogFrame && hasSignal)
        {
            kickFlux = ComputeBandSpectralFlux(bassOnlyMode ? 32.0 : 40.0, bassOnlyMode ? 130.0 : 135.0, freqPerBin);
            snareFlux = bassOnlyMode ? 0f : ComputeBandSpectralFlux(180.0, 3500.0, freqPerBin);
        }

        Array.Copy(_logMagnitudes, _prevLogMagnitudes, HalfFft);
        _hasPrevLogFrame = hasSignal;

        float combinedFlux = bassOnlyMode ? kickFlux * 1.25f : (kickFlux + 0.45f * snareFlux);

        // Rolling mean & std of spectral flux (Z-score adaptive onset detector)
        float meanFlux = 0f;
        float stdFlux = 0f;
        if (_fluxHistoryCount > 0)
        {
            for (int i = 0; i < _fluxHistoryCount; i++)
                meanFlux += _fluxHistory[i];
            meanFlux /= _fluxHistoryCount;

            float varAcc = 0f;
            for (int i = 0; i < _fluxHistoryCount; i++)
            {
                float d = _fluxHistory[i] - meanFlux;
                varAcc += d * d;
            }
            stdFlux = MathF.Sqrt(varAcc / _fluxHistoryCount);
        }

        float zThreshold = (float)(2.40 - 1.45 * beatSensitivity);
        float dynamicThreshold = meanFlux + zThreshold * MathF.Max(stdFlux, 0.018f);

        float pulseDecayRate = (float)(18.0 - 13.5 * beatDecay);
        float pulseDecay = (float)Math.Exp(-deltaSeconds * pulseDecayRate);

        bool isBeat = false;
        bool isKickBeat = false;
        bool isSnareBeat = false;

        if (hasSignal &&
            _fluxHistoryCount >= 8 &&
            combinedFlux > 0.04f &&
            combinedFlux >= _prevCombinedFlux &&
            combinedFlux > dynamicThreshold &&
            (!bassOnlyMode || normBass > 0.20f) &&
            (_virtualTimeSeconds - _lastBeatTimeSeconds) >= MinBeatCooldownSeconds)
        {
            isBeat = true;
            isKickBeat = bassOnlyMode || kickFlux >= snareFlux * 0.5f;
            isSnareBeat = !bassOnlyMode && (!isKickBeat || snareFlux > kickFlux * 0.6f);

            double dtBeat = _virtualTimeSeconds - _lastBeatTimeSeconds;
            if (dtBeat >= 0.28 && dtBeat <= 1.15)
            {
                _beatIntervals[_beatIntervalIndex] = dtBeat;
                _beatIntervalIndex = (_beatIntervalIndex + 1) % BeatIntervalHistorySize;
                if (_beatIntervalCount < BeatIntervalHistorySize) _beatIntervalCount++;
                _estimatedBpm = ComputeMedianBpmLocked();
            }

            _lastBeatTimeSeconds = _virtualTimeSeconds;
            _pendingBeat = true;
            _pendingKickBeat |= isKickBeat;
            _pendingSnareBeat |= isSnareBeat;

            _beatIntensity = 1.0f;
            _beatPulse = 1.0f;
            _kickPulse = isKickBeat ? 1.0f : MathF.Max(_kickPulse, 0.4f);
            if (isSnareBeat) _snarePulse = 1.0f;
        }
        else
        {
            _beatIntensity *= pulseDecay;
            _beatPulse *= pulseDecay;
            _kickPulse *= pulseDecay;
            _snarePulse *= pulseDecay;
        }

        if (hasSignal)
        {
            _fluxHistory[_fluxHistoryIndex] = combinedFlux;
            _fluxHistoryIndex = (_fluxHistoryIndex + 1) % FluxHistorySize;
            if (_fluxHistoryCount < FluxHistorySize) _fluxHistoryCount++;
        }
        _prevCombinedFlux = combinedFlux;

        if (_virtualTimeSeconds - _lastBeatTimeSeconds > 3.5)
        {
            _estimatedBpm = 0;
        }

        // dt-aware asymmetric Attack / Release envelope:
        // - Fast Attack on transients/kicks (tau 8..28 ms)
        // - Silky Release driven by TransitionSmoothness, Smoothing & FeelPreset (tau 35..520 ms)
        double transSmooth = Math.Clamp(settings?.TransitionSmoothness ?? 0.55, 0.0, 0.95);
        double relControl = Math.Clamp(transSmooth * 0.72 + smoothing * 0.28, 0.0, 1.0);
        MusicFeelPreset feel = settings?.FeelPreset ?? MusicFeelPreset.BalancedPretty;
        double tauAttack = feel switch
        {
            MusicFeelPreset.SharpClub => 0.008,
            MusicFeelPreset.BassHeavy => 0.009,
            MusicFeelPreset.EnergeticParty => 0.011,
            MusicFeelPreset.CozySmooth => 0.026,
            _ => 0.014
        };
        double releaseFeelMul = feel switch
        {
            MusicFeelPreset.CozySmooth => 1.35,
            MusicFeelPreset.SharpClub => 0.70,
            MusicFeelPreset.EnergeticParty => 0.85,
            MusicFeelPreset.BassHeavy => 0.88,
            _ => 1.0
        };
        double tauRelease = Math.Clamp((0.042 + Math.Pow(relControl, 1.5) * 0.38) * releaseFeelMul, 0.035, 0.52);

        float attackAlpha = (float)Math.Clamp(1.0 - Math.Exp(-deltaSeconds / tauAttack), 0.15, 1.0);
        float releaseAlpha = (float)Math.Clamp(1.0 - Math.Exp(-deltaSeconds / tauRelease), 0.02, Math.Min(0.92, attackAlpha * 0.85));

        for (int i = 0; i < SpectrumBands; i++)
        {
            float target = hasSignal ? Math.Clamp(_rawBands[i] * gain * signalGate, 0f, 1f) : 0f;
            float alpha = target > _smoothBands[i] ? attackAlpha : releaseAlpha;
            _smoothBands[i] += (target - _smoothBands[i]) * alpha;
        }

        _smoothBass = SmoothValue(_smoothBass, normBass, attackAlpha, releaseAlpha);
        _smoothMid = SmoothValue(_smoothMid, normMid, attackAlpha, releaseAlpha);
        _smoothHigh = SmoothValue(_smoothHigh, normHigh, attackAlpha, releaseAlpha);
        _smoothOverall = SmoothValue(_smoothOverall, normOverall, attackAlpha, releaseAlpha);
        _isActiveAudio = (hasSignal && signalGate > 0.05f) || _smoothOverall > 0.015f;

        return new AudioAnalysisFrame
        {
            Spectrum32 = (float[])_smoothBands.Clone(),
            Bass = _smoothBass,
            Mid = _smoothMid,
            High = _smoothHigh,
            OverallLevel = _smoothOverall,
            IsBeat = isBeat,
            IsKickBeat = isKickBeat,
            IsSnareBeat = isSnareBeat,
            BeatIntensity = _beatIntensity,
            BeatPulse = _beatPulse,
            KickPulse = _kickPulse,
            SnarePulse = _snarePulse,
            EstimatedBpm = _estimatedBpm,
            IsActiveAudio = _isActiveAudio
        };
    }

    private float ComputeBandSpectralFlux(double fStart, double fEnd, double freqPerBin)
    {
        int start = Math.Clamp((int)Math.Floor(fStart / freqPerBin), 1, HalfFft - 1);
        int end = Math.Clamp((int)Math.Ceiling(fEnd / freqPerBin), start + 1, HalfFft);

        float sum = 0f;
        int count = end - start;
        for (int i = start; i < end; i++)
        {
            float diff = _logMagnitudes[i] - _prevLogMagnitudes[i];
            if (diff > 0f)
                sum += diff;
        }

        return sum / Math.Max(1, count);
    }

    private int ComputeMedianBpmLocked()
    {
        if (_beatIntervalCount < 2)
            return _estimatedBpm;

        Span<double> sorted = stackalloc double[_beatIntervalCount];
        for (int i = 0; i < _beatIntervalCount; i++)
            sorted[i] = _beatIntervals[i];
        sorted.Sort();

        double median = _beatIntervalCount % 2 == 1
            ? sorted[_beatIntervalCount / 2]
            : 0.5 * (sorted[_beatIntervalCount / 2 - 1] + sorted[_beatIntervalCount / 2]);

        if (median <= 0.01) return 0;
        int bpm = (int)Math.Round(60.0 / median);
        return bpm is >= 60 and <= 200 ? bpm : Math.Clamp(bpm, 60, 200);
    }

    private float ComputeRangeEnergy(double fStart, double fEnd, double freqPerBin, int half)
    {
        int start = Math.Clamp((int)Math.Floor(fStart / freqPerBin), 1, half - 1);
        int end = Math.Clamp((int)Math.Ceiling(fEnd / freqPerBin), start + 1, half);

        float maxVal = 0f;
        float sum = 0f;
        for (int i = start; i < end; i++)
        {
            float m = _magnitudes[i];
            if (m > maxVal) maxVal = m;
            sum += m;
        }

        float avg = sum / Math.Max(1, end - start);
        return 0.72f * maxVal + 0.28f * avg;
    }

    private static float SmoothValue(float current, float target, float riseAlpha, float fallAlpha)
    {
        float a = target > current ? riseAlpha : fallAlpha;
        return current + (target - current) * a;
    }

    private AudioAnalysisFrame BuildSnapshotLocked()
    {
        return new AudioAnalysisFrame
        {
            Spectrum32 = (float[])_smoothBands.Clone(),
            Bass = _smoothBass,
            Mid = _smoothMid,
            High = _smoothHigh,
            OverallLevel = _smoothOverall,
            IsBeat = _pendingBeat,
            IsKickBeat = _pendingKickBeat,
            IsSnareBeat = _pendingSnareBeat,
            BeatIntensity = _beatIntensity,
            BeatPulse = _beatPulse,
            KickPulse = _kickPulse,
            SnarePulse = _snarePulse,
            EstimatedBpm = _estimatedBpm,
            IsActiveAudio = _isActiveAudio
        };
    }

    private static void Radix2Fft(float[] real, float[] imag)
    {
        int n = real.Length;

        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }

            int m = n >> 1;
            while (m >= 1 && j >= m)
            {
                j -= m;
                m >>= 1;
            }
            j += m;
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            float wLenRe = (float)Math.Cos(angle);
            float wLenIm = (float)Math.Sin(angle);

            int halfLen = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                float wRe = 1f;
                float wIm = 0f;

                for (int k = 0; k < halfLen; k++)
                {
                    int uIdx = i + k;
                    int vIdx = uIdx + halfLen;

                    float vRe = real[vIdx] * wRe - imag[vIdx] * wIm;
                    float vIm = real[vIdx] * wIm + imag[vIdx] * wRe;

                    real[vIdx] = real[uIdx] - vRe;
                    imag[vIdx] = imag[uIdx] - vIm;
                    real[uIdx] += vRe;
                    imag[uIdx] += vIm;

                    float nextWRe = wRe * wLenRe - wIm * wLenIm;
                    float nextWIm = wRe * wLenIm + wIm * wLenRe;
                    wRe = nextWRe;
                    wIm = nextWIm;
                }
            }
        }
    }
}
