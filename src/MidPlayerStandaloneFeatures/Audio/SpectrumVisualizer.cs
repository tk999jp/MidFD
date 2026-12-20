using System.Diagnostics;
using System.Drawing.Drawing2D;
using MidFD.Localization;
using MidFD.StandaloneVisuals;

namespace MidFD.StandaloneAudio;

internal sealed class AudioSpectrumCapture
{
    internal const int FrameSize = 2048;
    private const int Capacity = 8192;
    private readonly float[] _leftRing = new float[Capacity];
    private readonly float[] _rightRing = new float[Capacity];
    private int _writeIndex;
    private int _count;
    private int _sampleRate;
    private int _channelCount;
    private int _sequence;
    private int _resetVersion;
    internal int ResetVersion => Volatile.Read(ref _resetVersion);
    private long _generation;
    private long _frameVersion;
    internal long CurrentGeneration => Volatile.Read(ref _generation);

    internal void Reset(long generation, int sampleRate = 0)
    {
        Interlocked.Increment(ref _sequence);
        Interlocked.Increment(ref _resetVersion);
        Volatile.Write(ref _generation, generation);
        Volatile.Write(ref _writeIndex, 0);
        Volatile.Write(ref _count, 0);
        Volatile.Write(ref _sampleRate, Math.Max(0, sampleRate));
        Volatile.Write(ref _channelCount, 0);
        Interlocked.Increment(ref _sequence);
        Interlocked.Increment(ref _frameVersion);
    }

    internal void Publish(ReadOnlySpan<float> interleaved, int channels, int sampleRate, long generation)
    {
        if (channels <= 0 || sampleRate <= 0 || generation != Volatile.Read(ref _generation)) return;
        int resetVersion = Volatile.Read(ref _resetVersion);
        int frames = interleaved.Length / channels;
        if (frames <= 0) return;

        Interlocked.Increment(ref _sequence);
        int cursor = Volatile.Read(ref _writeIndex);
        for (int frame = 0; frame < frames; frame++)
        {
            int offset = frame * channels;
            float left = interleaved[offset];
            float right = channels > 1 ? interleaved[offset + 1] : left;
            _leftRing[cursor] = float.IsFinite(left) ? left : 0f;
            _rightRing[cursor] = float.IsFinite(right) ? right : 0f;
            cursor = (cursor + 1) % Capacity;
        }

        if (generation == Volatile.Read(ref _generation) && resetVersion == Volatile.Read(ref _resetVersion))
        {
            Volatile.Write(ref _writeIndex, cursor);
            Volatile.Write(ref _count, Math.Min(Capacity, Volatile.Read(ref _count) + frames));
            Volatile.Write(ref _sampleRate, sampleRate);
            Volatile.Write(ref _channelCount, channels);
            Interlocked.Increment(ref _frameVersion);
        }
        Interlocked.Increment(ref _sequence);
    }

    internal bool TryCopyLatestFrame(Span<float> destination, out int sampleRate, out long generation, out long frameVersion)
    {
        sampleRate = 0;
        generation = 0;
        frameVersion = 0;
        if (destination.Length < FrameSize) return false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            int resetVersion = Volatile.Read(ref _resetVersion);
            int before = Volatile.Read(ref _sequence);
            if ((before & 1) != 0) continue;
            int count = Volatile.Read(ref _count);
            int cursor = Volatile.Read(ref _writeIndex);
            int rate = Volatile.Read(ref _sampleRate);
            long currentGeneration = Volatile.Read(ref _generation);
            long currentFrameVersion = Volatile.Read(ref _frameVersion);
            if (count < FrameSize || rate <= 0) return false;

            int start = (cursor - FrameSize + Capacity) % Capacity;
            for (int index = 0; index < FrameSize; index++)
            {
                int source = (start + index) % Capacity;
                destination[index] = (_leftRing[source] + _rightRing[source]) * 0.5f;
            }

            int after = Volatile.Read(ref _sequence);
            if (before != after || (after & 1) != 0 || resetVersion != Volatile.Read(ref _resetVersion)) continue;
            sampleRate = rate;
            generation = currentGeneration;
            frameVersion = currentFrameVersion;
            return true;
        }
        return false;
    }

    internal bool TryCopyLatestStereoFrame(Span<float> left, Span<float> right, out int sampleRate,
        out int channelCount, out long generation, out long frameVersion)
    {
        sampleRate = 0;
        channelCount = 0;
        generation = 0;
        frameVersion = 0;
        if (left.Length < FrameSize || right.Length < FrameSize) return false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            int resetVersion = Volatile.Read(ref _resetVersion);
            int before = Volatile.Read(ref _sequence);
            if ((before & 1) != 0) continue;
            int count = Volatile.Read(ref _count);
            int cursor = Volatile.Read(ref _writeIndex);
            int rate = Volatile.Read(ref _sampleRate);
            int channels = Volatile.Read(ref _channelCount);
            long currentGeneration = Volatile.Read(ref _generation);
            long currentFrameVersion = Volatile.Read(ref _frameVersion);
            if (count < FrameSize || rate <= 0) return false;

            int start = (cursor - FrameSize + Capacity) % Capacity;
            for (int index = 0; index < FrameSize; index++)
            {
                int source = (start + index) % Capacity;
                left[index] = _leftRing[source];
                right[index] = _rightRing[source];
            }

            int after = Volatile.Read(ref _sequence);
            if (before != after || (after & 1) != 0 || resetVersion != Volatile.Read(ref _resetVersion)) continue;
            sampleRate = rate;
            channelCount = channels;
            generation = currentGeneration;
            frameVersion = currentFrameVersion;
            return true;
        }
        return false;
    }
}

internal sealed class AudioSpectrumAnalyzer
{
    internal const int BarCount = 64;
    internal const int FftSize = 2048;
    private const int Size = AudioSpectrumCapture.FrameSize;
    private readonly float[] _real = new float[Size];
    private readonly float[] _imaginary = new float[Size];
    private readonly float[] _rightReal = new float[Size];
    private readonly float[] _rightImaginary = new float[Size];
    private readonly float[] _window = new float[Size];
    private readonly (int Start, int End)[] _bands = new (int Start, int End)[BarCount];
    private readonly float[] _bandAmplitudes = new float[BarCount];
    private int _bandSampleRate;
    private float _lowBaseline;
    private float _previousLowEnergy;
    private float _lowEnergy;
    private float _midEnergy;
    private float _highEnergy;
    private float _beatStrength;

    internal AudioSpectrumAnalyzer()
    {
        for (int index = 0; index < Size; index++)
            _window[index] = 0.5f - (0.5f * MathF.Cos(2f * MathF.PI * index / (Size - 1)));
        ConfigureBands(48000);
    }

    internal void Process(ReadOnlySpan<float> samples, Span<float> bars)
    {
        ProcessStereo(samples, samples, 48000, bars);
    }

    internal void ProcessStereo(ReadOnlySpan<float> left, ReadOnlySpan<float> right, int sampleRate, Span<float> bars)
        => _ = ProcessStereo(left, right, sampleRate, bars, 1f / 30f);

    internal AudioSpectrumMetrics ProcessStereo(ReadOnlySpan<float> left, ReadOnlySpan<float> right,
        int sampleRate, Span<float> bars, float elapsedSeconds)
    {
        if (left.Length < Size || right.Length < Size || bars.Length < BarCount || sampleRate <= 0)
            throw new ArgumentException("Spectrum input has an invalid size.");
        if (_bandSampleRate != sampleRate) ConfigureBands(sampleRate);

        float leftPower = 0f;
        float rightPower = 0f;
        float peak = 0f;
        for (int index = 0; index < Size; index++)
        {
            float leftSample = float.IsFinite(left[index]) ? left[index] : 0f;
            float rightSample = float.IsFinite(right[index]) ? right[index] : 0f;
            leftPower += leftSample * leftSample;
            rightPower += rightSample * rightSample;
            peak = Math.Max(peak, Math.Max(Math.Abs(leftSample), Math.Abs(rightSample)));
            _real[index] = leftSample * _window[index];
            _imaginary[index] = 0f;
            _rightReal[index] = rightSample * _window[index];
            _rightImaginary[index] = 0f;
        }

        Transform(_real, _imaginary);
        Transform(_rightReal, _rightImaginary);
        const float amplitudeScale = 4f / Size;

        for (int band = 0; band < BarCount; band++)
        {
            (int start, int end) = _bands[band];
            float peakSquared = 0f;
            for (int bin = start; bin < end; bin++)
            {
                float leftMagnitude = (_real[bin] * _real[bin]) + (_imaginary[bin] * _imaginary[bin]);
                float rightMagnitude = (_rightReal[bin] * _rightReal[bin]) + (_rightImaginary[bin] * _rightImaginary[bin]);
                peakSquared = Math.Max(peakSquared, (leftMagnitude + rightMagnitude) * 0.5f);
            }
            _bandAmplitudes[band] = MathF.Sqrt(peakSquared) * amplitudeScale;
        }

        float rmsLeft = MathF.Sqrt(leftPower / Size);
        float rmsRight = MathF.Sqrt(rightPower / Size);
        float combinedRms = MathF.Sqrt((leftPower + rightPower) / (2f * Size));
        bool belowNoiseGate = combinedRms < 0.00012f;
        float lowRaw = BandGroupRms(0, 16);
        float midRaw = BandGroupRms(16, 42);
        float highRaw = BandGroupRms(42, BarCount);
        if (belowNoiseGate) lowRaw = midRaw = highRaw = 0f;

        float deltaSeconds = Math.Clamp(float.IsFinite(elapsedSeconds) ? elapsedSeconds : 1f / 30f, 0.001f, 0.12f);
        for (int band = 0; band < BarCount; band++)
        {
            float target = belowNoiseGate ? 0f : NormalizeForDisplay(_bandAmplitudes[band]);
            float current = float.IsFinite(bars[band]) ? bars[band] : 0f;
            bars[band] = Smooth(current, target, deltaSeconds, 0.022f, 0.19f);
        }

        float lowTarget = NormalizeForDisplay(lowRaw);
        float midTarget = NormalizeForDisplay(midRaw);
        float highTarget = NormalizeForDisplay(highRaw);
        _lowEnergy = Smooth(_lowEnergy, lowTarget, deltaSeconds, 0.025f, 0.22f);
        _midEnergy = Smooth(_midEnergy, midTarget, deltaSeconds, 0.025f, 0.22f);
        _highEnergy = Smooth(_highEnergy, highTarget, deltaSeconds, 0.025f, 0.22f);

        float lowRise = Math.Max(0f, lowRaw - _previousLowEnergy);
        float riseRatio = lowRise / Math.Max(0.004f, _lowBaseline * 0.55f);
        float signalGate = Math.Clamp((lowRaw - 0.0025f) / 0.025f, 0f, 1f);
        float beatTarget = Math.Clamp(riseRatio, 0f, 1f) * signalGate;
        _beatStrength = Smooth(_beatStrength, beatTarget, deltaSeconds, 0.018f, 0.21f);
        float baselineRate = lowRaw > _lowBaseline ? 0.12f : 0.018f;
        _lowBaseline += (lowRaw - _lowBaseline) * baselineRate;
        _previousLowEnergy = lowRaw;

        return new AudioSpectrumMetrics(rmsLeft, rmsRight, peak, _lowEnergy, _midEnergy, _highEnergy, _beatStrength);
    }

    private void ConfigureBands(int sampleRate)
    {
        _bandSampleRate = sampleRate;
        double nyquist = sampleRate * 0.5d;
        double minimum = Math.Min(28d, nyquist / 24d);
        double maximum = Math.Max(minimum * 1.05d, Math.Min(20000d, nyquist * 0.94d));
        for (int band = 0; band < BarCount; band++)
        {
            double lowHz = minimum * Math.Pow(maximum / minimum, band / (double)BarCount);
            double highHz = minimum * Math.Pow(maximum / minimum, (band + 1) / (double)BarCount);
            int start = Math.Clamp((int)Math.Floor(lowHz * Size / sampleRate), 1, (Size / 2) - 1);
            int end = Math.Clamp(Math.Max(start + 1, (int)Math.Ceiling(highHz * Size / sampleRate)), start + 1, Size / 2);
            _bands[band] = (start, end);
        }
    }

    private float BandGroupRms(int start, int end)
    {
        float sum = 0f;
        for (int band = start; band < end; band++)
            sum += _bandAmplitudes[band] * _bandAmplitudes[band];
        return MathF.Sqrt(sum / Math.Max(1, end - start));
    }

    private static float NormalizeForDisplay(float amplitude)
    {
        if (!float.IsFinite(amplitude) || amplitude <= 0.000025f) return 0f;
        const float displayGainDb = 9f;
        float decibels = (20f * MathF.Log10(amplitude)) + displayGainDb;
        return Math.Clamp((decibels + 78f) / 84f, 0f, 1f);
    }

    private static float Smooth(float current, float target, float elapsedSeconds, float attackSeconds, float releaseSeconds)
    {
        float timeConstant = target >= current ? attackSeconds : releaseSeconds;
        float amount = 1f - MathF.Exp(-elapsedSeconds / Math.Max(0.001f, timeConstant));
        return current + ((target - current) * amount);
    }

    internal void Reset(Span<float> smoothedBands)
    {
        smoothedBands.Clear();
        _lowBaseline = 0f;
        _previousLowEnergy = 0f;
        _lowEnergy = 0f;
        _midEnergy = 0f;
        _highEnergy = 0f;
        _beatStrength = 0f;
    }

    private static void Transform(float[] real, float[] imaginary)
    {
        int j = 0;
        for (int i = 1; i < Size; i++)
        {
            int bit = Size >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i >= j) continue;
            (real[i], real[j]) = (real[j], real[i]);
            (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
        }

        for (int length = 2; length <= Size; length <<= 1)
        {
            float angle = -2f * MathF.PI / length;
            float stepReal = MathF.Cos(angle);
            float stepImaginary = MathF.Sin(angle);
            int half = length >> 1;
            for (int offset = 0; offset < Size; offset += length)
            {
                float twiddleReal = 1;
                float twiddleImaginary = 0;
                for (int item = 0; item < half; item++)
                {
                    int even = offset + item;
                    int odd = even + half;
                    float oddReal = (real[odd] * twiddleReal) - (imaginary[odd] * twiddleImaginary);
                    float oddImaginary = (real[odd] * twiddleImaginary) + (imaginary[odd] * twiddleReal);
                    real[odd] = real[even] - oddReal;
                    imaginary[odd] = imaginary[even] - oddImaginary;
                    real[even] += oddReal;
                    imaginary[even] += oddImaginary;
                    float nextReal = (twiddleReal * stepReal) - (twiddleImaginary * stepImaginary);
                    twiddleImaginary = (twiddleReal * stepImaginary) + (twiddleImaginary * stepReal);
                    twiddleReal = nextReal;
                }
            }
        }
    }
}

internal readonly record struct AudioSpectrumMetrics(
    float RmsLeft,
    float RmsRight,
    float Peak,
    float LowEnergy,
    float MidEnergy,
    float HighEnergy,
    float BeatStrength)
{
    internal static AudioSpectrumMetrics Empty => default;
}

internal sealed class AudioSpectrumMonitor : IDisposable
{
    private readonly AudioSpectrumCapture _capture;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _worker;
    private readonly AudioSpectrumAnalyzer _analyzer = new();
    private readonly float[] _left = new float[AudioSpectrumCapture.FrameSize];
    private readonly float[] _right = new float[AudioSpectrumCapture.FrameSize];
    private readonly float[] _bars = new float[AudioSpectrumAnalyzer.BarCount];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _lastResetVersion;
    private long _lastFrameVersion = -1;
    private long _lastGeneration = long.MinValue;
    private double _lastProcessTime;
    private bool _hasPublishedFrame;
    private int _enabled;
    private bool _disposed;

    internal event Action<AudioSpectrumFrame>? Updated;
    internal bool Enabled => Volatile.Read(ref _enabled) != 0;

    internal void SetEnabled(bool enabled)
    {
        if (_disposed) return;
        Volatile.Write(ref _enabled, enabled ? 1 : 0);
    }

    internal AudioSpectrumMonitor(AudioSpectrumCapture capture)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _worker = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            int resetVersion = _capture.ResetVersion;
            if (!Enabled)
            {
                _lastResetVersion = resetVersion;
                if (_hasPublishedFrame)
                {
                    long disabledGeneration = _capture.CurrentGeneration;
                    _analyzer.Reset(_bars);
                    Array.Clear(_left);
                    Array.Clear(_right);
                    _lastGeneration = disabledGeneration;
                    _lastFrameVersion = -1;
                    _lastProcessTime = _clock.Elapsed.TotalSeconds;
                    _hasPublishedFrame = false;
                    Updated?.Invoke(CreateFrame(0, 0, disabledGeneration, AudioSpectrumMetrics.Empty));
                }

                try { await Task.Delay(100, _shutdown.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                continue;
            }

            if (_capture.TryCopyLatestStereoFrame(_left, _right, out int sampleRate, out int channels,
                out long generation, out long version))
            {
                if (generation != _lastGeneration || resetVersion != _lastResetVersion)
                {
                    _lastResetVersion = resetVersion;
                    _lastGeneration = generation;
                    _lastFrameVersion = -1;
                    _analyzer.Reset(_bars);
                    _lastProcessTime = _clock.Elapsed.TotalSeconds;
                    _hasPublishedFrame = false;
                }
                if (version != _lastFrameVersion)
                {
                    double now = _clock.Elapsed.TotalSeconds;
                    float elapsed = _lastProcessTime <= 0d
                        ? 1f / 30f
                        : (float)Math.Clamp(now - _lastProcessTime, 0.001d, 0.12d);
                    _lastProcessTime = now;
                    _lastFrameVersion = version;
                    AudioSpectrumMetrics metrics = _analyzer.ProcessStereo(_left, _right, sampleRate, _bars, elapsed);
                    _hasPublishedFrame = true;
                    Updated?.Invoke(CreateFrame(channels, sampleRate, generation, metrics));
                }
            }
            else if (_lastGeneration != _capture.CurrentGeneration || _hasPublishedFrame || resetVersion != _lastResetVersion)
            {
                _lastResetVersion = resetVersion;
                _lastGeneration = _capture.CurrentGeneration;
                _lastFrameVersion = -1;
                _analyzer.Reset(_bars);
                Array.Clear(_left);
                Array.Clear(_right);
                _lastProcessTime = _clock.Elapsed.TotalSeconds;
                _hasPublishedFrame = false;
                Updated?.Invoke(CreateFrame(0, 0, _capture.CurrentGeneration, AudioSpectrumMetrics.Empty));
            }

            try { await Task.Delay(33, _shutdown.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private AudioSpectrumFrame CreateFrame(int channels, int sampleRate, long generation, AudioSpectrumMetrics metrics)
        => new(_bars.ToArray(), _left.ToArray(), _right.ToArray(), channels, generation, sampleRate,
            metrics.RmsLeft, metrics.RmsRight, metrics.Peak, metrics.LowEnergy, metrics.MidEnergy,
            metrics.HighEnergy, metrics.BeatStrength, _lastResetVersion);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _shutdown.Cancel();
        try { _worker.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }
        _shutdown.Dispose();
    }
}

internal sealed record AudioSpectrumFrame(
    float[] Bands,
    float[] Left,
    float[] Right,
    int ChannelCount,
    long Generation,
    int SampleRate,
    float RmsLeft,
    float RmsRight,
    float Peak,
    float LowEnergy,
    float MidEnergy,
    float HighEnergy,
    float BeatStrength,
    int ResetVersion = 0);

internal enum SpectrumVisualizerMode
{
    Spectrum,
    Waveform,
    Radial,
    NeonSpectrum,
    Aurora,
    PulseRing,
    Starfield,
    Off
}

internal sealed class SpectrumVisualizerControl : Control
{
    private enum SourceMode { None, Pcm }

    private static readonly Color[] AuroraLayerColors =
    [
        Color.FromArgb(105, 30, 220, 195),
        Color.FromArgb(92, 126, 93, 245),
        Color.FromArgb(76, 245, 103, 187),
        Color.FromArgb(68, 18, 140, 255),
        Color.FromArgb(54, 94, 250, 192)
    ];

    private const int StarCount = 112;
    private const int MeteorCount = 12;
    private const int PulseCount = 6;
    private const int AuroraPointCount = 96;
    private const float SilenceFloor = 0.00012f;

    private readonly float[] _levels = new float[AudioSpectrumAnalyzer.BarCount];
    private readonly float[] _left = new float[AudioSpectrumCapture.FrameSize];
    private readonly float[] _right = new float[AudioSpectrumCapture.FrameSize];
    private readonly float[] _leftTrail = new float[AudioSpectrumCapture.FrameSize];
    private readonly float[] _rightTrail = new float[AudioSpectrumCapture.FrameSize];
    private readonly float[] _peakLevels = new float[AudioSpectrumAnalyzer.BarCount];
    private readonly Color[] _bandColors = CreateBandColors();
    private readonly SolidBrush[] _bandBrushes;
    private readonly SolidBrush[] _glowBrushes;
    private readonly SolidBrush[] _reflectionBrushes;
    private readonly Pen[] _bandPens;
    private readonly Pen[] _bandGlowPens;
    private readonly Pen[] _starPens;
    private readonly Pen[] _starGlowPens;
    private readonly SolidBrush[] _starBrushes;
    private readonly Pen[] _pulsePens;
    private readonly Pen[] _trailLeftPens;
    private readonly Pen[] _trailRightPens;
    private readonly LinearGradientBrush?[] _auroraGradients = new LinearGradientBrush?[AuroraLayerColors.Length];
    private readonly SolidBrush _modeBadgeBrush = new(Color.FromArgb(188, 10, 14, 21));
    private readonly Pen _gridPen = new(Color.FromArgb(26, 149, 178, 202), 1f);
    private readonly Pen _baselinePen = new(Color.FromArgb(105, 174, 201, 220), 1f);
    private readonly Pen _peakPen = new(Color.FromArgb(228, 229, 244, 255), 1.2f);
    private readonly Pen _waveLeftCorePen = new(Color.FromArgb(235, 83, 223, 238), 1.7f);
    private readonly Pen _waveLeftGlowPen = new(Color.FromArgb(65, 68, 215, 245), 7f);
    private readonly Pen _waveLeftMidPen = new(Color.FromArgb(120, 75, 209, 240), 3.6f);
    private readonly Pen _waveRightCorePen = new(Color.FromArgb(235, 255, 173, 96), 1.7f);
    private readonly Pen _waveRightGlowPen = new(Color.FromArgb(62, 255, 154, 82), 7f);
    private readonly Pen _waveRightMidPen = new(Color.FromArgb(116, 255, 162, 89), 3.6f);
    private readonly Pen _auroraOutlinePen = new(Color.FromArgb(125, 158, 232, 231), 1.1f);
    private readonly SolidBrush _centerBrush = new(Color.FromArgb(48, 19, 30, 48));
    private readonly GraphicsPath _leftWavePath = new();
    private readonly GraphicsPath _rightWavePath = new();
    private readonly GraphicsPath _leftTrailPath = new();
    private readonly GraphicsPath _rightTrailPath = new();
    private readonly GraphicsPath _auroraPath = new();
    private readonly PointF[] _leftPoints = new PointF[AudioSpectrumCapture.FrameSize];
    private readonly PointF[] _rightPoints = new PointF[AudioSpectrumCapture.FrameSize];
    private readonly PointF[] _auroraPoints = new PointF[AuroraPointCount + 2];
    private readonly float[] _starX = new float[StarCount];
    private readonly float[] _starY = new float[StarCount];
    private readonly float[] _starDepth = new float[StarCount];
    private readonly float[] _starSpeed = new float[StarCount];
    private readonly float[] _meteorAngle = new float[MeteorCount];
    private readonly float[] _meteorAge = new float[MeteorCount];
    private readonly float[] _pulseAge = new float[PulseCount];
    private readonly System.Windows.Forms.Timer _animationTimer = new() { Interval = 33 };
    private readonly Random _random = new(16831);
    private string _caption = AppLocalization.Current.Get("player.visualizer.mode.spectrum");
    private SourceMode _mode;
    private SpectrumVisualizerMode _displayMode = SpectrumVisualizerMode.Spectrum;
    private int _channelCount = 2;
    private int _sampleRate = 48000;
    private int _frameReset;
    private long _frameGeneration = long.MinValue;
    private long _lastAnimationTick;
    private double _animationSeconds;
    private float _rmsLeft;
    private float _rmsRight;
    private float _peak;
    private float _lowEnergy;
    private float _midEnergy;
    private float _highEnergy;
    private float _beatStrength;
    private float _previousBeatStrength;
    private float _waveGain = 1f;
    private float _waveTrailAlpha;
    private bool _sourceActive;
    private bool _silenceFade;
    private int _nextPulse;
    private int _nextMeteor;
    private long _lastBeatTick;
    private Rectangle _auroraGradientBounds;

    private string _intensity = "standard";
    private Bitmap? _history, _canvas;
    private readonly SolidBrush _fade = new(Color.Black);
    private long _lastPaint;
    private float _energy, _beat;
    private int Strength => _intensity switch { "dynamic" => 2, "classic" => 0, _ => 1 };
    private float Drive => Strength * (0.25f + 0.35f * _energy + 0.4f * _beat);
    internal Size HistorySize => _history?.Size ?? Size.Empty;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string Intensity
    {
        get => _intensity;
        set
        {
            string normalized = value is "classic" or "dynamic" ? value : "standard";
            if (_intensity == normalized) return;
            _intensity = normalized;
            ReleaseHistory();
            Invalidate();
        }
    }

    internal void ClearFrame() => Clear();

    private void ReleaseHistory()
    {
        _history?.Dispose();
        _canvas?.Dispose();
        _history = _canvas = null;
        _lastPaint = 0;
    }

    protected override void OnResize(EventArgs e)
    {
        ReleaseHistory();
        base.OnResize(e);
    }

    internal bool IsAnimationTimerEnabled => _animationTimer.Enabled;
    internal bool WantsAudioFrames => Visible && _displayMode != SpectrumVisualizerMode.Off;
    internal SpectrumVisualizerMode DisplayMode => _displayMode;

    internal SpectrumVisualizerControl()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        BackColor = Color.FromArgb(12, 16, 24);
        ForeColor = Color.Gainsboro;
        MinimumSize = new Size(0, 42);
        Height = 48;
        AccessibleName = AppLocalization.Current.Get("player.visualizer.accessibleName");

        _bandBrushes = _bandColors.Select(color => new SolidBrush(color)).ToArray();
        _glowBrushes = _bandColors.Select(color => new SolidBrush(Color.FromArgb(52, color))).ToArray();
        _reflectionBrushes = _bandColors.Select(color => new SolidBrush(Color.FromArgb(43, color))).ToArray();
        _bandPens = _bandColors.Select(color => new Pen(color, 1.45f)).ToArray();
        _bandGlowPens = _bandColors.Select(color => new Pen(Color.FromArgb(62, color), 5.2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        }).ToArray();
        _starPens = Enumerable.Range(0, 16)
            .Select(index => new Pen(Color.FromArgb(174, _bandColors[index * _bandColors.Length / 16]), 1.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            }).ToArray();
        _starGlowPens = Enumerable.Range(0, 16)
            .Select(index => new Pen(Color.FromArgb(43, _bandColors[index * _bandColors.Length / 16]), 4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            }).ToArray();
        _starBrushes = Enumerable.Range(0, 16)
            .Select(index => new SolidBrush(Color.FromArgb(190, _bandColors[index * _bandColors.Length / 16]))).ToArray();
        _pulsePens = Enumerable.Range(0, 8)
            .Select(index => new Pen(Color.FromArgb(185 - (index * 16), ColorFromHsl(183f + (index * 20f), 0.86f, 0.68f)),
                Math.Max(1f, 2.3f - (index * 0.13f))))
            .ToArray();
        _trailLeftPens = CreateTrailPens(Color.FromArgb(93, 82, 225, 242));
        _trailRightPens = CreateTrailPens(Color.FromArgb(93, 255, 177, 104));
        Array.Fill(_pulseAge, -1f);
        Array.Fill(_meteorAge, -1f);

        for (int index = 0; index < StarCount; index++)
            ResetStar(index);
        _animationTimer.Tick += (_, _) => AdvanceAnimation();
    }

    internal void SetPcmMode()
    {
        if (_mode != SourceMode.Pcm)
        {
            ClearSignalState();
            _frameGeneration = long.MinValue;
            _channelCount = 2;
        }
        _caption = AppLocalization.Current.Format("player.visualizer.pcmCaption", DisplayModeName(_displayMode));
        AccessibleName = AppLocalization.Current.Get("player.visualizer.pcmAccessibleName");
        _mode = SourceMode.Pcm;
        UpdateAnimationTimer();
        Invalidate();
    }

    internal void SetDisplayMode(SpectrumVisualizerMode mode)
    {
        bool changed = _displayMode != mode;
        _displayMode = mode;
        _caption = _mode switch
        {
            SourceMode.Pcm => AppLocalization.Current.Format("player.visualizer.pcmCaption", DisplayModeName(mode)),
            _ => DisplayModeName(mode)
        };
        if (changed)
        {
            if (mode == SpectrumVisualizerMode.Off)
            {
                bool fading = _silenceFade;
                ClearSignalState();
                _silenceFade = fading;
            }
            else ResetModeTransientState();
        }
        Visible = mode != SpectrumVisualizerMode.Off;
        UpdateAnimationTimer();
        if (changed) Invalidate();
    }

    private static string DisplayModeName(SpectrumVisualizerMode mode) => mode switch
    {
        SpectrumVisualizerMode.NeonSpectrum => AppLocalization.Current.Get("player.visualizer.mode.neonSpectrum"),
        SpectrumVisualizerMode.Aurora => AppLocalization.Current.Get("player.visualizer.mode.aurora"),
        SpectrumVisualizerMode.PulseRing => AppLocalization.Current.Get("player.visualizer.mode.pulseRing"),
        SpectrumVisualizerMode.Starfield => AppLocalization.Current.Get("player.visualizer.mode.starfield"),
        SpectrumVisualizerMode.Waveform => AppLocalization.Current.Get("player.visualizer.mode.waveform"),
        SpectrumVisualizerMode.Radial => AppLocalization.Current.Get("player.visualizer.mode.radial"),
        SpectrumVisualizerMode.Off => AppLocalization.Current.Get("player.visualizer.mode.off"),
        _ => AppLocalization.Current.Get("player.visualizer.mode.spectrum")
    };

    internal void SetPcmLevels(float[] levels)
    {
        if (_mode != SourceMode.Pcm || levels.Length < _levels.Length || IsDisposed) return;
        if (InvokeRequired)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke((Action)(() => SetPcmLevels(levels))); } catch (InvalidOperationException) { }
            return;
        }
        Array.Copy(levels, _levels, _levels.Length);
        for (int index = 0; index < _levels.Length; index++)
            _peakLevels[index] = Math.Max(_peakLevels[index], _levels[index]);
        _sourceActive = _levels.Any(value => value > 0.001f);
        _silenceFade = false;
        UpdateAnimationTimer();
        Invalidate();
    }

    internal void SetPcmFrame(AudioSpectrumFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke((Action)(() => SetPcmFrame(frame))); } catch (InvalidOperationException) { }
            return;
        }
        if (!WantsAudioFrames) return;
        if (_mode != SourceMode.Pcm) SetPcmMode();
        if (frame.Generation != _frameGeneration || frame.ResetVersion != _frameReset)
        {
            _frameReset = frame.ResetVersion;
            // An empty frame marks pause/stop. Keep the previous frame long enough to fade it.
            if (frame.ChannelCount > 0) ClearSignalState();
            _frameGeneration = frame.Generation;
        }

        if (frame.ChannelCount <= 0 || Math.Max(frame.RmsLeft, frame.RmsRight) < SilenceFloor)
        {
            if (!_sourceActive) return;
            _sourceActive = false;
            _silenceFade = true;
            UpdateAnimationTimer();
            return;
        }

        if (_sourceActive)
        {
            Array.Copy(_left, _leftTrail, _left.Length);
            Array.Copy(_right, _rightTrail, _right.Length);
            _waveTrailAlpha = 0.42f;
        }
        if (frame.Bands.Length >= _levels.Length) Array.Copy(frame.Bands, _levels, _levels.Length);
        if (frame.Left.Length >= _left.Length) Array.Copy(frame.Left, _left, _left.Length);
        if (frame.Right.Length >= _right.Length) Array.Copy(frame.Right, _right, _right.Length);

        bool wasActive = _sourceActive;
        _sourceActive = true;
        _silenceFade = false;
        _channelCount = Math.Clamp(frame.ChannelCount, 1, 2);
        _sampleRate = frame.SampleRate > 0 ? frame.SampleRate : 48000;
        _rmsLeft = Math.Max(0f, frame.RmsLeft);
        _rmsRight = Math.Max(0f, frame.RmsRight);
        _peak = Math.Max(0f, frame.Peak);
        _lowEnergy = Math.Clamp(frame.LowEnergy, 0f, 1f);
        _midEnergy = Math.Clamp(frame.MidEnergy, 0f, 1f);
        _highEnergy = Math.Clamp(frame.HighEnergy, 0f, 1f);
        _beatStrength = Math.Clamp(frame.BeatStrength, 0f, 1f);

        float rms = Math.Max(_rmsLeft, _channelCount > 1 ? _rmsRight : _rmsLeft);
        float targetWaveGain = rms < SilenceFloor ? 1f : Math.Clamp(0.36f / rms, 1f, 48f);
        _waveGain = wasActive
            ? _waveGain + ((targetWaveGain - _waveGain) * (targetWaveGain > _waveGain ? 0.28f : 0.12f))
            : targetWaveGain;
        for (int index = 0; index < _levels.Length; index++)
            _peakLevels[index] = Math.Max(_peakLevels[index], _levels[index]);
        DetectBeat();
        UpdateAnimationTimer();
        if (!wasActive) Invalidate();
    }

    internal void Clear()
    {
        _mode = SourceMode.None;
        _caption = AppLocalization.Current.Get("player.visualizer.stopped");
        AccessibleName = AppLocalization.Current.Get("player.visualizer.stopped");
        _frameGeneration = long.MinValue;
        ClearSignalState();
        UpdateAnimationTimer();
        Invalidate();
    }

    private void DetectBeat()
    {
        if (_beatStrength >= 0.58f && _previousBeatStrength < 0.42f
            && Environment.TickCount64 - _lastBeatTick >= 210)
        {
            _beat = _beatStrength;
            _lastBeatTick = Environment.TickCount64;
            for (int offset = 0; offset < 3; offset++)
                _pulseAge[(_nextPulse + offset) % PulseCount] = -0.12f * offset;
            _nextPulse = (_nextPulse + 3) % PulseCount;
            for (int offset = 0; offset < 2; offset++)
            {
                int index = (_nextMeteor + offset) % MeteorCount;
                _meteorAngle[index] = (float)(_random.NextDouble() * Math.PI * 2d);
                _meteorAge[index] = 0f;
            }
            _nextMeteor = (_nextMeteor + 2) % MeteorCount;
        }
        _previousBeatStrength = _beatStrength;
    }

    private void ClearSignalState()
    {
        _energy = _beat = 0f;
        Array.Clear(_levels);
        Array.Clear(_left);
        Array.Clear(_right);
        Array.Clear(_leftTrail);
        Array.Clear(_rightTrail);
        Array.Clear(_peakLevels);
        _rmsLeft = _rmsRight = _peak = 0f;
        _lowEnergy = _midEnergy = _highEnergy = _beatStrength = _previousBeatStrength = 0f;
        _waveGain = 1f;
        _waveTrailAlpha = 0f;
        _sourceActive = false;
        _silenceFade = false;
        ResetModeTransientState();
    }

    private void ResetModeTransientState()
    {
        ReleaseHistory();
        Array.Clear(_peakLevels);
        Array.Fill(_pulseAge, -1f);
        Array.Fill(_meteorAge, -1f);
        _waveTrailAlpha = 0f;
        _previousBeatStrength = 0f;
        _lastBeatTick = 0;
        _animationSeconds = 0d;
        _lastAnimationTick = Environment.TickCount64;
        for (int index = 0; index < StarCount; index++)
            ResetStar(index);
    }

    private void AdvanceAnimation()
    {
        long now = Environment.TickCount64;
        float elapsed = _lastAnimationTick == 0
            ? 1f / 30f
            : (float)Math.Clamp((now - _lastAnimationTick) / 1000d, 0.001d, 0.12d);
        _lastAnimationTick = now;
        AdvanceEnvelope(elapsed);
    }

    internal void AdvanceEnvelope(float elapsed)
    {
        _energy += (Math.Clamp(Math.Max(_rmsLeft, _rmsRight) * 4f, 0f, 1f) - _energy)
            * (1f - MathF.Exp(-elapsed * 9f));
        _beat = Math.Max(_beatStrength, _beat * MathF.Exp(-elapsed * 6f));
        _animationSeconds += elapsed * (1f + Drive * 0.8f);
        _waveTrailAlpha = Math.Max(0f, _waveTrailAlpha - (elapsed * 1.6f));

        for (int index = 0; index < _peakLevels.Length; index++)
            _peakLevels[index] = Math.Max(_levels[index], _peakLevels[index] - (elapsed * 0.62f));
        for (int index = 0; index < _pulseAge.Length; index++)
        {
            if (_pulseAge[index] >= 0f) _pulseAge[index] += elapsed;
            else if (_pulseAge[index] > -1f)
            {
                _pulseAge[index] += elapsed;
                if (_pulseAge[index] >= 0f) _pulseAge[index] = 0f;
            }
        }
        for (int index = 0; index < _meteorAge.Length; index++)
            if (_meteorAge[index] >= 0f) _meteorAge[index] += elapsed * 1.65f;

        if (_silenceFade)
        {
            float release = MathF.Exp(-elapsed / 0.19f);
            float waveRelease = MathF.Exp(-elapsed / 0.13f);
            for (int index = 0; index < _levels.Length; index++)
                _levels[index] *= release;
            for (int index = 0; index < _left.Length; index++)
            {
                _left[index] *= waveRelease;
                _right[index] *= waveRelease;
            }
            _rmsLeft *= release;
            _rmsRight *= release;
            _peak *= release;
            _lowEnergy *= release;
            _midEnergy *= release;
            _highEnergy *= release;
            _beatStrength *= release;
            if (!HasResidualVisualState())
            {
                Array.Clear(_levels);
                Array.Clear(_left);
                Array.Clear(_right);
                Array.Clear(_peakLevels);
                _silenceFade = false;
                ReleaseHistory();
            }
        }

        if (_displayMode == SpectrumVisualizerMode.Starfield && _sourceActive)
        {
            float speedScale = 0.22f + (_lowEnergy * 1.38f) + (_beatStrength * 0.62f);
            for (int index = 0; index < StarCount; index++)
            {
                _starDepth[index] -= elapsed * _starSpeed[index] * speedScale * (1f + Drive * (0.5f + _beat));
                if (_starDepth[index] <= 0.045f) ResetStar(index);
            }
        }

        UpdateAnimationTimer();
        Invalidate();
    }

    private bool HasResidualVisualState()
        => _waveTrailAlpha > 0.01f
            || _levels.Any(value => value > 0.006f)
            || _peakLevels.Any(value => value > 0.006f)
            || _pulseAge.Any(value => value >= 0f && value < 0.65f)
            || _meteorAge.Any(value => value >= 0f && value < 1f);

    private void UpdateAnimationTimer()
    {
        bool shouldRun = Visible && _displayMode != SpectrumVisualizerMode.Off
            && (_sourceActive || _silenceFade || HasResidualVisualState());
        if (shouldRun && !_animationTimer.Enabled)
        {
            _lastAnimationTick = Environment.TickCount64;
            _animationTimer.Start();
        }
        else if (!shouldRun && _animationTimer.Enabled)
        {
            _animationTimer.Stop();
            _lastAnimationTick = 0;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics graphics = e.Graphics;
        graphics.Clear(BackColor);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (_mode == SourceMode.None || _displayMode == SpectrumVisualizerMode.Off)
        {
            DrawModeBadge(graphics);
            return;
        }

        if (Strength > 0 && _displayMode != SpectrumVisualizerMode.Spectrum)
        {
            if (Visible && ClientSize.Width > 28 && ClientSize.Height > 24 && (_sourceActive || _silenceFade))
                DrawWithHistory(graphics);
        }
        else DrawScene(graphics);
        DrawModeBadge(graphics);
    }

    private void DrawWithHistory(Graphics target)
    {
        if (_history is null)
        {
            // Bound fill rate as well as the allocation on high-DPI monitors.
            double scale = Math.Min(1d, 1280d / Math.Max(ClientSize.Width, ClientSize.Height));
            int width = Math.Max(1, (int)(ClientSize.Width * scale));
            int height = Math.Max(1, (int)(ClientSize.Height * scale));
            _history = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            _canvas = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        }
        long now = Environment.TickCount64;
        if (_lastPaint == 0 || now - _lastPaint >= 15)
        {
            using (Graphics layer = Graphics.FromImage(_canvas!))
            {
                layer.Clear(BackColor);
                if (_lastPaint != 0)
                {
                    layer.DrawImageUnscaled(_history, 0, 0);
                    double halfLife = Strength == 2 ? 340d : 160d;
                    int opacity = (int)Math.Round(255d * (1d - Math.Pow(0.5d, (now - _lastPaint) / halfLife)));
                    _fade.Color = Color.FromArgb(opacity, BackColor);
                    layer.FillRectangle(_fade, 0, 0, _history.Width, _history.Height);
                }
                if (_sourceActive)
                {
                    layer.SmoothingMode = SmoothingMode.AntiAlias;
                    layer.ScaleTransform((float)_history.Width / ClientSize.Width, (float)_history.Height / ClientSize.Height);
                    DrawScene(layer);
                }
            }
            (_history, _canvas) = (_canvas, _history);
            _lastPaint = now;
        }
        target.DrawImage(_history!, ClientRectangle);
    }

    private void DrawScene(Graphics graphics)
    {
        RectangleF area = new(10f, 8f, Math.Max(0f, ClientSize.Width - 20f), Math.Max(0f, ClientSize.Height - 16f));
        if (area.Width > 8f && area.Height > 8f)
        {
            GraphicsState state = graphics.Save();
            graphics.IntersectClip(area);
            DrawFrequencyGrid(graphics, area);
            switch (_displayMode)
            {
                case SpectrumVisualizerMode.Waveform:
                    DrawWaveform(graphics, area);
                    break;
                case SpectrumVisualizerMode.Aurora:
                    DrawAurora(graphics, area);
                    break;
                case SpectrumVisualizerMode.Radial:
                    DrawRadial(graphics, area);
                    break;
                case SpectrumVisualizerMode.PulseRing:
                    DrawPulseRing(graphics, area);
                    break;
                case SpectrumVisualizerMode.Starfield:
                    DrawStarfield(graphics, area);
                    break;
                case SpectrumVisualizerMode.NeonSpectrum:
                    DrawNeonSpectrum(graphics, area);
                    break;
                default:
                    DrawSpectrum(graphics, area);
                    break;
            }
            graphics.Restore(state);
        }
    }

    private void DrawFrequencyGrid(Graphics graphics, RectangleF area)
    {
        for (int line = 1; line < 4; line++)
        {
            float y = area.Top + (area.Height * line / 4f);
            graphics.DrawLine(_gridPen, area.Left, y, area.Right, y);
        }
    }

    private void DrawSpectrum(Graphics graphics, RectangleF area)
    {
        float slot = area.Width / _levels.Length;
        float barWidth = Math.Max(1f, slot * 0.72f);
        float baseline = area.Bottom - Math.Max(4f, area.Height * 0.06f);
        float maxHeight = Math.Max(5f, area.Height * 0.88f);
        graphics.DrawLine(_baselinePen, area.Left, baseline, area.Right, baseline);

        for (int index = 0; index < _levels.Length; index++)
        {
            float level = Math.Clamp(_levels[index], 0f, 1f);
            float height = Math.Max(1f, level * maxHeight);
            float x = area.Left + (index * slot) + ((slot - barWidth) * 0.5f);
            FillPill(graphics, _bandBrushes[index], new RectangleF(x, baseline - height, barWidth, height));
            float peakY = baseline - (Math.Clamp(_peakLevels[index], 0f, 1f) * maxHeight);
            graphics.DrawLine(_peakPen, x - 0.4f, peakY, x + barWidth + 0.4f, peakY);
        }
    }

    private void DrawNeonSpectrum(Graphics graphics, RectangleF area)
    {
        float baseline = area.Top + (area.Height * 0.75f);
        float slot = area.Width / _levels.Length;
        float barWidth = Math.Max(1f, slot * 0.63f);
        float maxHeight = area.Height * 0.68f;
        int glowIndex = Math.Clamp((int)Math.Round(_beatStrength * 4f), 0, 4);
        graphics.DrawLine(_pulsePens[glowIndex], area.Left, baseline, area.Right, baseline);

        for (int line = 1; line <= 5; line++)
        {
            float ratio = line / 6f;
            float y = baseline + (area.Height * 0.23f * ratio * ratio);
            graphics.DrawLine(_gridPen, area.Left + (area.Width * (0.08f * ratio)), y,
                area.Right - (area.Width * (0.08f * ratio)), y);
        }
        for (int line = 0; line <= 8; line++)
        {
            float ratio = line / 8f;
            float x = area.Left + (area.Width * ratio);
            float horizonX = area.Left + (area.Width * (0.5f + ((ratio - 0.5f) * 0.18f)));
            graphics.DrawLine(_gridPen, horizonX, baseline, x, area.Bottom);
        }

        for (int index = 0; index < _levels.Length; index++)
        {
            float level = Math.Clamp(_levels[index], 0f, 1f);
            float height = Math.Max(1f, level * maxHeight);
            float x = area.Left + (index * slot) + ((slot - barWidth) * 0.5f);
            var glow = new RectangleF(x - 1.7f, baseline - height - 2f, barWidth + 3.4f, height + 4f);
            int hue = (index + (int)(Drive * 11f)) % _levels.Length;
            if (Strength > 0)
            {
                float spread = 2 + 5 * Drive;
                FillPill(graphics, _reflectionBrushes[hue], RectangleF.Inflate(glow, spread, spread));
                FillPill(graphics, _glowBrushes[hue], RectangleF.Inflate(glow, spread / 2, spread / 2));
            }
            FillPill(graphics, _glowBrushes[hue], glow);
            FillPill(graphics, _bandBrushes[hue], new RectangleF(x, baseline - height, barWidth, height));

            if (Strength > 0) graphics.DrawLine(_peakPen, x + barWidth / 2, baseline, x + barWidth / 2, baseline - height);
            float reflectionHeight = Math.Min(area.Height * 0.18f, height * 0.26f);
            for (int stripe = 0; stripe < 3; stripe++)
            {
                float stripY = baseline + (stripe * reflectionHeight / 3f);
                float stripHeight = Math.Max(1f, reflectionHeight / 4f);
                FillPill(graphics, Strength > 0 && stripe < 2 ? (stripe == 0 ? _bandBrushes[hue] : _glowBrushes[hue]) : _reflectionBrushes[hue],
                    new RectangleF(x + (stripe * 0.2f), stripY, Math.Max(1f, barWidth - (stripe * 0.4f)), stripHeight));
            }
            float peakY = baseline - (Math.Clamp(_peakLevels[index], 0f, 1f) * maxHeight);
            graphics.DrawLine(_peakPen, x - 1f, peakY, x + barWidth + 1f, peakY);
        }
    }

    private void DrawWaveform(Graphics graphics, RectangleF area)
    {
        float plotLeft = area.Left + 5f;
        float plotWidth = Math.Max(1f, area.Width - 10f);
        int count = AudioSpectrumCapture.FrameSize;
        int windowSamples = Math.Clamp((int)Math.Round(_sampleRate * 0.045d), 1, AudioSpectrumCapture.FrameSize);
        bool stereo = _channelCount > 1;
        float laneHeight = (area.Height - (stereo ? 12f : 4f)) / (stereo ? 2f : 1f);
        float leftCenter = area.Top + (stereo ? laneHeight * 0.5f : area.Height * 0.5f);
        float rightCenter = area.Top + laneHeight + 6f + (laneHeight * 0.5f);
        float amplitude = Math.Max(2f, laneHeight * 0.42f);

        graphics.DrawLine(_gridPen, plotLeft, leftCenter, plotLeft + plotWidth, leftCenter);
        if (stereo)
            graphics.DrawLine(_gridPen, plotLeft, rightCenter, plotLeft + plotWidth, rightCenter);

        if (_waveTrailAlpha > 0.02f)
        {
            BuildWavePath(_leftTrail, _leftPoints, _leftTrailPath, count, windowSamples, plotLeft, plotWidth, leftCenter, amplitude);
            int trail = Math.Clamp((int)Math.Ceiling(_waveTrailAlpha * 4f), 1, 3);
            graphics.DrawPath(_trailLeftPens[trail], _leftTrailPath);
            if (stereo)
            {
                BuildWavePath(_rightTrail, _rightPoints, _rightTrailPath, count, windowSamples, plotLeft, plotWidth, rightCenter, amplitude);
                graphics.DrawPath(_trailRightPens[trail], _rightTrailPath);
            }
        }

        BuildWavePath(_left, _leftPoints, _leftWavePath, count, windowSamples, plotLeft, plotWidth, leftCenter, amplitude);
        _waveLeftGlowPen.Width = _waveRightGlowPen.Width = 7 + Drive * 10;
        _waveLeftMidPen.Width = _waveRightMidPen.Width = 3.6f + Drive * 3;
        graphics.DrawPath(_waveLeftGlowPen, _leftWavePath);
        graphics.DrawPath(_waveLeftMidPen, _leftWavePath);
        graphics.DrawPath(_waveLeftCorePen, _leftWavePath);
        if (stereo)
        {
            BuildWavePath(_right, _rightPoints, _rightWavePath, count, windowSamples, plotLeft, plotWidth, rightCenter, amplitude);
            graphics.DrawPath(_waveRightGlowPen, _rightWavePath);
            graphics.DrawPath(_waveRightMidPen, _rightWavePath);
            graphics.DrawPath(_waveRightCorePen, _rightWavePath);
        }
    }

    private void BuildWavePath(float[] samples, PointF[] points, GraphicsPath path, int count,
        int windowSamples, float left, float width, float center, float amplitude)
    {
        int start = FindPositiveZeroCrossing(samples);
        for (int index = 0; index < count; index++)
        {
            int sampleIndex = (start + (index * windowSamples / count)) % AudioSpectrumCapture.FrameSize;
            float value = Math.Clamp(samples[sampleIndex] * _waveGain, -1f, 1f);
            points[index] = new PointF(left + ((index * width) / (count - 1)),
                center - (value * amplitude));
        }
        path.Reset();
        path.AddLines(points);
    }

    private static int FindPositiveZeroCrossing(float[] samples)
    {
        int limit = Math.Min(samples.Length / 3, 512);
        for (int index = 1; index < limit; index++)
            if (samples[index - 1] <= 0f && samples[index] > 0f) return index;
        return 0;
    }

    private void DrawAurora(Graphics graphics, RectangleF area)
    {
        int sampleCount = AuroraPointCount;
        float motion = 0.14f + (_lowEnergy * 0.28f) + (_midEnergy * 0.22f);
        Rectangle bounds = Rectangle.Round(area);
        EnsureAuroraGradients(bounds);

        for (int layer = 0; layer < 3 + Strength; layer++)
        {
            float baseline = area.Bottom - (area.Height * (0.05f + (layer * 0.115f)));
            float heightScale = area.Height * (0.22f - (layer * 0.025f) + Drive * 0.22f);
            for (int index = 0; index < sampleCount; index++)
            {
                float ratio = index / (float)(sampleCount - 1);
                int sampleIndex = Math.Clamp((int)(ratio * (AudioSpectrumCapture.FrameSize - 1)), 0,
                    AudioSpectrumCapture.FrameSize - 1);
                float wave = (_left[sampleIndex] + _right[sampleIndex]) * 0.5f * _waveGain;
                float slow = MathF.Sin((ratio * 5.8f) + ((float)_animationSeconds * 0.58f) + (layer * 1.3f));
                float fine = MathF.Sin((ratio * 17f) - ((float)_animationSeconds * 0.92f) + (layer * 2.1f));
                float offset = (wave * heightScale * (0.36f + (_midEnergy * 0.22f)))
                    + (slow * heightScale * motion * 0.42f)
                    + (fine * heightScale * _highEnergy * 0.12f);
                _auroraPoints[index] = new PointF(area.Left + (area.Width * ratio),
                    Math.Clamp(baseline - offset, area.Top + 2f, area.Bottom));
            }
            _auroraPoints[sampleCount] = new PointF(area.Right, area.Bottom + 1f);
            _auroraPoints[sampleCount + 1] = new PointF(area.Left, area.Bottom + 1f);
            _auroraPath.Reset();
            _auroraPath.AddPolygon(_auroraPoints);
            graphics.FillPath(_auroraGradients[layer]!, _auroraPath);
            graphics.DrawPath(_auroraOutlinePen, _auroraPath);
        }
    }

    private void EnsureAuroraGradients(Rectangle bounds)
    {
        if (_auroraGradientBounds == bounds && _auroraGradients.All(brush => brush is not null)) return;

        foreach (LinearGradientBrush? brush in _auroraGradients)
            brush?.Dispose();
        for (int index = 0; index < AuroraLayerColors.Length; index++)
        {
            Color color = AuroraLayerColors[index];
            _auroraGradients[index] = new LinearGradientBrush(bounds,
                Color.FromArgb(8, color), color, LinearGradientMode.Vertical);
        }
        _auroraGradientBounds = bounds;
    }

    private void DrawRadial(Graphics graphics, RectangleF area)
    {
        float size = Math.Max(0f, Math.Min(area.Width, area.Height) - 12f);
        if (size <= 4f) return;
        float centerX = area.Left + (area.Width * 0.5f);
        float centerY = area.Top + (area.Height * 0.5f);
        float outer = size * 0.48f;
        float inner = size * (0.15f + (_lowEnergy * 0.075f) + Drive * 0.035f);
        float rotation = (float)_animationSeconds * 0.075f;
        float ringRadius = inner * 0.82f;
        graphics.FillEllipse(_centerBrush, centerX - ringRadius, centerY - ringRadius, ringRadius * 2f, ringRadius * 2f);
        graphics.DrawEllipse(_baselinePen, centerX - ringRadius, centerY - ringRadius, ringRadius * 2f, ringRadius * 2f);
        graphics.DrawEllipse(_gridPen, centerX - (outer * 0.72f), centerY - (outer * 0.72f), outer * 1.44f, outer * 1.44f);

        for (int index = 0; index < _levels.Length; index++)
        {
            float angle = rotation + ((MathF.Tau * index / _levels.Length) - (MathF.PI / 2f));
            float level = Math.Clamp(_levels[index], 0f, 1f);
            float end = inner + (level * (outer - inner));
            float x1 = centerX + (MathF.Cos(angle) * inner);
            float y1 = centerY + (MathF.Sin(angle) * inner);
            float x2 = centerX + (MathF.Cos(angle) * end);
            float y2 = centerY + (MathF.Sin(angle) * end);
            graphics.DrawLine(_bandGlowPens[index], x1, y1, x2, y2);
            graphics.DrawLine(_bandPens[index], x1, y1, x2, y2);
            for (int ring = 1; ring <= Strength; ring++)
            {
                float phase = -angle - rotation * (ring + 2);
                float r = inner * (0.3f + ring * 0.16f + 0.32f * level);
                float dx = MathF.Cos(phase), dy = MathF.Sin(phase);
                graphics.DrawLine(_bandPens[_levels.Length - 1 - index],
                    centerX + dx * r, centerY + dy * r, centerX + dx * inner, centerY + dy * inner);
            }
            if (level > 0.12f)
                graphics.FillEllipse(_bandBrushes[index], x2 - 1.5f, y2 - 1.5f, 3f, 3f);
        }
    }

    private void DrawPulseRing(Graphics graphics, RectangleF area)
    {
        float size = Math.Max(0f, Math.Min(area.Width, area.Height) - 8f);
        if (size <= 4f) return;
        float centerX = area.Left + (area.Width * 0.5f);
        float centerY = area.Top + (area.Height * 0.5f);
        float outer = size * 0.48f;
        float inner = size * (0.18f + (_lowEnergy * 0.05f) + Drive * _beat * 0.085f);
        float rotation = (float)_animationSeconds * 0.045f;
        graphics.FillEllipse(_centerBrush, centerX - inner, centerY - inner, inner * 2f, inner * 2f);
        graphics.DrawEllipse(_baselinePen, centerX - inner, centerY - inner, inner * 2f, inner * 2f);

        for (int index = 0; index < _levels.Length; index++)
        {
            float angle = rotation + ((MathF.Tau * index / _levels.Length) - (MathF.PI / 2f));
            float level = Math.Clamp(_levels[index], 0f, 1f);
            float end = inner + (level * (outer - inner));
            float x1 = centerX + (MathF.Cos(angle) * inner);
            float y1 = centerY + (MathF.Sin(angle) * inner);
            float x2 = centerX + (MathF.Cos(angle) * end);
            float y2 = centerY + (MathF.Sin(angle) * end);
            graphics.DrawLine(_bandGlowPens[index], x1, y1, x2, y2);
            graphics.DrawLine(_bandPens[index], x1, y1, x2, y2);
        }
        for (int index = 0; index < _pulseAge.Length; index++)
        {
            float age = _pulseAge[index];
            if (age < 0f || age > 0.62f) continue;
            float progress = age / 0.62f;
            float radius = inner + ((outer - inner) * progress);
            int pen = Math.Clamp((int)Math.Round((1f - progress) * (_pulsePens.Length - 1)), 0, _pulsePens.Length - 1);
            for (int particle = 0; particle < Strength * 10; particle++)
            {
                float phase = particle * 2.39996f + rotation + age * 0.35f;
                float r = radius + progress * _starSpeed[particle] * size * 0.19f;
                float diameter = 1 + (1 - progress) * 4;
                graphics.FillEllipse(_starBrushes[particle % 16], centerX + MathF.Cos(phase) * r,
                    centerY + MathF.Sin(phase) * r, diameter, diameter);
            }
            graphics.DrawEllipse(_pulsePens[pen], centerX - radius, centerY - radius, radius * 2f, radius * 2f);
        }
    }

    private void DrawStarfield(Graphics graphics, RectangleF area)
    {
        float centerX = area.Left + (area.Width * 0.5f);
        float centerY = area.Top + (area.Height * 0.5f);
        float halfWidth = area.Width * 0.5f;
        float halfHeight = area.Height * 0.5f;
        graphics.DrawEllipse(_gridPen, centerX - (halfWidth * 0.3f), centerY - (halfHeight * 0.3f),
            halfWidth * 0.6f, halfHeight * 0.6f);

        for (int index = 0; index < StarCount; index++)
        {
            float depth = Math.Clamp(_starDepth[index], 0.045f, 1f);
            float previousDepth = Math.Min(1f, depth + (_starSpeed[index] * (0.025f + Drive * 0.16f) * (0.22f + (_lowEnergy * 1.38f))));
            float scale = 0.04f + ((1f - depth) * 1.35f);
            float previousScale = 0.04f + ((1f - previousDepth) * 1.35f);
            if (Strength > 0)
            {
                scale *= 1 + Drive * (0.55f - depth);
                previousScale *= 1 + Drive * (0.55f - previousDepth);
            }
            float x = centerX + (_starX[index] * halfWidth * scale);
            float y = centerY + (_starY[index] * halfHeight * scale);
            float oldX = centerX + (_starX[index] * halfWidth * previousScale);
            float oldY = centerY + (_starY[index] * halfHeight * previousScale);
            int palette = (index * 7 + (int)(_highEnergy * 5f + 5 * Drive)) % _starPens.Length;
            float size = 1f + ((1f - depth) * (2.2f + (_highEnergy * 2f)));
            graphics.DrawLine(_starGlowPens[palette], oldX, oldY, x, y);
            graphics.DrawLine(_starPens[palette], oldX, oldY, x, y);
            graphics.FillEllipse(_starBrushes[palette], x - (size * 0.5f), y - (size * 0.5f), size, size);
        }
        for (int index = 0; index < MeteorCount; index++)
        {
            float age = _meteorAge[index];
            if (age < 0f || age > 0.72f) continue;
            float headRadius = area.Width * 0.62f * (age / 0.72f);
            float tailRadius = Math.Max(0f, headRadius - (area.Width * 0.11f));
            float cos = MathF.Cos(_meteorAngle[index]);
            float sin = MathF.Sin(_meteorAngle[index]);
            float x1 = centerX + (cos * tailRadius);
            float y1 = centerY + (sin * tailRadius);
            float x2 = centerX + (cos * headRadius);
            float y2 = centerY + (sin * headRadius);
            int pen = Math.Clamp((int)(_highEnergy * (_starPens.Length - 1)), 0, _starPens.Length - 1);
            graphics.DrawLine(_starGlowPens[pen], x1, y1, x2, y2);
            graphics.DrawLine(_starPens[pen], x1, y1, x2, y2);
        }
    }

    private void DrawModeBadge(Graphics graphics)
    {
        Size measured = TextRenderer.MeasureText(_caption, Font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        Rectangle badge = new(8, 4, Math.Min(ClientSize.Width - 12, measured.Width + 16), Math.Min(ClientSize.Height - 6, measured.Height + 5));
        if (badge.Width <= 0 || badge.Height <= 0) return;
        graphics.FillRectangle(_modeBadgeBrush, badge);
        TextRenderer.DrawText(graphics, _caption, Font, Rectangle.Inflate(badge, -7, -2), ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    private void FillPill(Graphics graphics, Brush brush, RectangleF bounds)
    {
        if (bounds.Width <= 0f || bounds.Height <= 0f) return;
        float cap = Math.Min(bounds.Width, bounds.Height);
        float middle = Math.Max(0f, bounds.Height - cap);
        if (middle > 0f)
            graphics.FillRectangle(brush, bounds.X, bounds.Y + (cap * 0.5f), bounds.Width, middle);
        graphics.FillEllipse(brush, bounds.X, bounds.Y, bounds.Width, cap);
        if (middle > 0f)
            graphics.FillEllipse(brush, bounds.X, bounds.Bottom - cap, bounds.Width, cap);
    }

    private void ResetStar(int index)
    {
        _starX[index] = ((float)_random.NextDouble() * 2f) - 1f;
        _starY[index] = ((float)_random.NextDouble() * 2f) - 1f;
        _starDepth[index] = 0.12f + ((float)_random.NextDouble() * 0.88f);
        _starSpeed[index] = 0.28f + ((float)_random.NextDouble() * 0.82f);
    }

    private static Pen[] CreateTrailPens(Color color)
        => Enumerable.Range(0, 4).Select(index => new Pen(Color.FromArgb(28 + (index * 18), color), 1f + (index * 0.55f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        }).ToArray();

    private static Color[] CreateBandColors()
        => Enumerable.Range(0, AudioSpectrumAnalyzer.BarCount)
            .Select(index => ColorFromHsl(188f + (170f * index / (AudioSpectrumAnalyzer.BarCount - 1)), 0.84f, 0.59f))
            .ToArray();

    private static Color ColorFromHsl(float hue, float saturation, float lightness)
    {
        hue %= 360f;
        float chroma = (1f - Math.Abs((2f * lightness) - 1f)) * saturation;
        float x = chroma * (1f - Math.Abs((hue / 60f % 2f) - 1f));
        float m = lightness - (chroma / 2f);
        (float r, float g, float b) = hue switch
        {
            < 60f => (chroma, x, 0f), < 120f => (x, chroma, 0f), < 180f => (0f, chroma, x),
            < 240f => (0f, x, chroma), < 300f => (x, 0f, chroma), _ => (chroma, 0f, x)
        };
        return Color.FromArgb(255, (int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseHistory();
            _fade.Dispose();
            _animationTimer.Dispose();
            _leftWavePath.Dispose();
            _rightWavePath.Dispose();
            _leftTrailPath.Dispose();
            _rightTrailPath.Dispose();
            _auroraPath.Dispose();
            foreach (LinearGradientBrush? brush in _auroraGradients)
                brush?.Dispose();
            foreach (SolidBrush item in _bandBrushes.Concat(_glowBrushes).Concat(_reflectionBrushes).Concat(_starBrushes))
                item.Dispose();
            foreach (Pen item in _bandPens.Concat(_bandGlowPens).Concat(_starPens).Concat(_starGlowPens)
                .Concat(_pulsePens).Concat(_trailLeftPens).Concat(_trailRightPens))
                item.Dispose();
            _gridPen.Dispose();
            _baselinePen.Dispose();
            _peakPen.Dispose();
            _waveLeftCorePen.Dispose();
            _waveLeftGlowPen.Dispose();
            _waveLeftMidPen.Dispose();
            _waveRightCorePen.Dispose();
            _waveRightGlowPen.Dispose();
            _waveRightMidPen.Dispose();
            _auroraOutlinePen.Dispose();
            _centerBrush.Dispose();
            _modeBadgeBrush.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            if (_displayMode == SpectrumVisualizerMode.Off) ReleaseHistory();
            else ClearSignalState();
        }
        UpdateAnimationTimer();
    }
}
