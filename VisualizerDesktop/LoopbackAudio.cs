using NAudio.CoreAudioApi;
using NAudio.Wave;

using Lanternfish.Visualizer;

namespace Lanternfish.VisualizerPreview;

internal sealed class LoopbackAudio : IDisposable
{
    private const int RingSize = 192000;
    private readonly AudioPipeline _pipeline = new();
    private readonly float[] _ring = new float[RingSize];
    private readonly float[] _drain = new float[16384];
    private readonly object _ringGate = new();

    private WasapiLoopbackCapture? _capture;
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private int _read;
    private int _write;
    private int _count;

    public AudioPipeline Pipeline => _pipeline;
    public string DeviceName { get; private set; } = "No audio device";
    public int SampleRate { get; private set; }

    public void Start()
    {
        _enumerator = new MMDeviceEnumerator();
        _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

        DeviceName = _device.FriendlyName;
        _capture = new WasapiLoopbackCapture(_device);
        SampleRate = _capture.WaveFormat.SampleRate;
        _pipeline.Configure(SampleRate);
        _capture.DataAvailable += OnDataAvailable;
        _capture.StartRecording();
    }

    public void Update(double deltaSeconds)
    {
        if (_capture == null) return;

        int received = 0;
        while (true)
        {
            int count;
            lock (_ringGate)
            {
                count = Math.Min(_count, _drain.Length);
                for (int i = 0; i < count; i++)
                {
                    _drain[i] = _ring[_read];
                    _read = (_read + 1) % _ring.Length;
                }
                _count -= count;
            }

            if (count == 0) break;
            _pipeline.PushSamples(_drain, count);
            received += count;
        }

        if (received == 0)
            _pipeline.PushSilence(Math.Max(1, (int)(deltaSeconds * SampleRate)));

        _pipeline.Update(deltaSeconds);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_capture == null) return;

        int channels = Math.Max(1, _capture.WaveFormat.Channels);
        int bytesPerSample = _capture.WaveFormat.BitsPerSample / 8;
        int bytesPerFrame = channels * bytesPerSample;
        if (bytesPerSample <= 0 || bytesPerFrame <= 0) return;

        lock (_ringGate)
        {
            for (int offset = 0; offset + bytesPerFrame <= e.BytesRecorded; offset += bytesPerFrame)
            {
                float sum = 0.0f;
                for (int channel = 0; channel < channels; channel++)
                {
                    int sampleOffset = offset + channel * bytesPerSample;
                    sum += ReadSample(e.Buffer, sampleOffset, bytesPerSample);
                }

                if (_count == _ring.Length)
                {
                    _read = (_read + 1) % _ring.Length;
                    _count--;
                }

                _ring[_write] = sum / channels;
                _write = (_write + 1) % _ring.Length;
                _count++;
            }
        }
    }

    private float ReadSample(byte[] buffer, int offset, int bytesPerSample)
    {
        if (_capture?.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat && bytesPerSample == 4)
            return BitConverter.ToSingle(buffer, offset);

        if (_capture?.WaveFormat.Encoding == WaveFormatEncoding.Pcm && bytesPerSample == 2)
            return BitConverter.ToInt16(buffer, offset) / 32768.0f;

        return 0.0f;
    }

    public void Dispose()
    {
        if (_capture == null) return;

        _capture.DataAvailable -= OnDataAvailable;
        _capture.StopRecording();
        _capture.Dispose();
        _capture = null;
        _device?.Dispose();
        _device = null;
        _enumerator?.Dispose();
        _enumerator = null;
    }
}
