using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Lanternfish.VisualizerPreview;

internal sealed class VisualizerHost : IDisposable
{
    private const int ConstantBufferBytes = 80;

    private readonly Form _window;
    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;
    private IDXGISwapChain _swapChain = null!;
    private ID3D11RenderTargetView _backBufferRtv = null!;
    private ID3D11Texture2D[] _frameBuffers = new ID3D11Texture2D[2];
    private ID3D11RenderTargetView[] _frameRtvs = new ID3D11RenderTargetView[2];
    private ID3D11ShaderResourceView[] _frameSrvs = new ID3D11ShaderResourceView[2];
    private ID3D11Texture2D _spectrumTexture = null!;
    private ID3D11ShaderResourceView _spectrumSrv = null!;
    private ID3D11VertexShader _fullscreenVs = null!;
    private ID3D11PixelShader? _scenePs;
    private ID3D11Buffer _constantBuffer = null!;
    private ID3D11SamplerState _linearClampSampler = null!;
    private FileSystemWatcher? _watcher;

    private string _activeShaderPath;
    private volatile bool _shaderDirty = true;
    private bool _feedbackResetPending;
    private int _currentFrame;
    private int _lastWidth;
    private int _lastHeight;

    public string Status { get; private set; } = "Starting";

    public VisualizerHost(Form window, string shaderPath)
    {
        if (Marshal.SizeOf<SceneConstants>() != ConstantBufferBytes)
            throw new InvalidOperationException("SceneConstants must be exactly 80 bytes.");

        _window = window;
        _activeShaderPath = Path.GetFullPath(shaderPath);

        CreateDevice();
        CreateSpectrumTexture();
        CreateFullscreenVertexShader();
        CreatePingPongBuffers(window.ClientSize.Width, window.ClientSize.Height);
        WatchShaderDirectory();
        ReportAdapter();
    }

    public void UpdateAndRender(SceneConstants constants, float[] bands)
    {
        if (_shaderDirty) ReloadShader();
        if (_feedbackResetPending)
        {
            _feedbackResetPending = false;
            ClearFeedbackBuffers();
        }

        unsafe
        {
            var mapped = _context.Map(_constantBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
            Marshal.StructureToPtr(constants, mapped.DataPointer, false);
            _context.Unmap(_constantBuffer, 0);

            var mappedSpectrum = _context.Map(_spectrumTexture, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
            Marshal.Copy(bands, 0, mappedSpectrum.DataPointer, 64);
            _context.Unmap(_spectrumTexture, 0);
        }

        int nextFrame = (_currentFrame + 1) % 2;
        _context.RSSetViewport(new Viewport(0, 0, _window.ClientSize.Width, _window.ClientSize.Height));
        _context.OMSetRenderTargets(_frameRtvs[nextFrame]);
        _context.ClearRenderTargetView(_frameRtvs[nextFrame], new Color4(0, 0, 0, 0));
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_fullscreenVs);

        if (_scenePs != null)
        {
            _context.PSSetShader(_scenePs);
            _context.PSSetConstantBuffer(0, _constantBuffer);
            _context.PSSetShaderResource(0, _spectrumSrv);
            _context.PSSetShaderResource(1, _frameSrvs[_currentFrame]);
            _context.PSSetSampler(0, _linearClampSampler);
            _context.Draw(3, 0);
        }

        _context.PSSetShaderResource(0, null!);
        _context.PSSetShaderResource(1, null!);
        _context.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>(), null);

        using (var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0))
            _context.CopyResource(backBuffer, _frameBuffers[nextFrame]);

        _swapChain.Present(0, PresentFlags.None);
        _currentFrame = nextFrame;
    }

    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0 || (width == _lastWidth && height == _lastHeight)) return;

        _context.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>(), null);
        _backBufferRtv.Dispose();
        _swapChain.ResizeBuffers(2, (uint)width, (uint)height, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
        using (var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0))
            _backBufferRtv = _device.CreateRenderTargetView(backBuffer);

        CreatePingPongBuffers(width, height);
        _lastWidth = width;
        _lastHeight = height;
    }

    public void ChangeScene(string shaderPath)
    {
        _activeShaderPath = Path.GetFullPath(shaderPath);
        WatchShaderDirectory();
        _shaderDirty = true;
        _feedbackResetPending = true;
    }

    private void CreateDevice()
    {
        D3D11.D3D11CreateDeviceAndSwapChain(
            null,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_0 },
            new SwapChainDescription
            {
                BufferCount = 2,
                BufferDescription = new ModeDescription(
                    (uint)Math.Max(1, _window.ClientSize.Width),
                    (uint)Math.Max(1, _window.ClientSize.Height),
                    Format.B8G8R8A8_UNorm),
                Windowed = true,
                OutputWindow = _window.Handle,
                SampleDescription = new SampleDescription(1, 0),
                SwapEffect = SwapEffect.FlipDiscard,
                BufferUsage = Usage.RenderTargetOutput,
            },
            out IDXGISwapChain? swapChain,
            out ID3D11Device? device,
            out _,
            out ID3D11DeviceContext? context).CheckError();

        _swapChain = swapChain ?? throw new InvalidOperationException("D3D11 did not return a swap chain.");
        _device = device ?? throw new InvalidOperationException("D3D11 did not return a device.");
        _context = context ?? throw new InvalidOperationException("D3D11 did not return a device context.");

        using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _backBufferRtv = _device.CreateRenderTargetView(backBuffer);
        _constantBuffer = _device.CreateBuffer(new BufferDescription(
            ConstantBufferBytes, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        _linearClampSampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
        });
    }

    private void CreateSpectrumTexture()
    {
        _spectrumTexture = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = 64,
            Height = 1,
            Format = Format.R32_Float,
            MipLevels = 1,
            ArraySize = 1,
            BindFlags = BindFlags.ShaderResource,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
            SampleDescription = new SampleDescription(1, 0),
        });
        _spectrumSrv = _device.CreateShaderResourceView(_spectrumTexture);
    }

    private void CreateFullscreenVertexShader()
    {
        const string source = """
            struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
            VSOut main(uint id : SV_VertexID) {
                VSOut o;
                o.uv = float2((id << 1) & 2, id & 2);
                o.pos = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
                return o;
            }
            """;

        var blob = Compiler.Compile(source, "main", "fullscreen", "vs_5_0");
        _fullscreenVs = _device.CreateVertexShader(blob.ToArray());
    }

    private void CreatePingPongBuffers(int width, int height)
    {
        for (int i = 0; i < 2; i++)
        {
            _frameSrvs[i]?.Dispose();
            _frameRtvs[i]?.Dispose();
            _frameBuffers[i]?.Dispose();
        }

        var description = new Texture2DDescription
        {
            Width = (uint)Math.Max(1, width),
            Height = (uint)Math.Max(1, height),
            Format = Format.B8G8R8A8_UNorm,
            MipLevels = 1,
            ArraySize = 1,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            SampleDescription = new SampleDescription(1, 0),
        };

        for (int i = 0; i < 2; i++)
        {
            _frameBuffers[i] = _device.CreateTexture2D(description);
            _frameRtvs[i] = _device.CreateRenderTargetView(_frameBuffers[i]);
            _frameSrvs[i] = _device.CreateShaderResourceView(_frameBuffers[i]);
        }

        _lastWidth = width;
        _lastHeight = height;
        ClearFeedbackBuffers();
    }

    private void ClearFeedbackBuffers()
    {
        for (int i = 0; i < 2; i++)
            _context.ClearRenderTargetView(_frameRtvs[i], new Color4(0, 0, 0, 0));
    }

    private void WatchShaderDirectory()
    {
        _watcher?.Dispose();
        string directory = Path.GetDirectoryName(_activeShaderPath)!;
        _watcher = new FileSystemWatcher(directory, "*.hlsl")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        _watcher.Changed += OnShaderFileChanged;
        _watcher.Created += OnShaderFileChanged;
        _watcher.Renamed += OnShaderFileChanged;
    }

    private void OnShaderFileChanged(object sender, FileSystemEventArgs e)
    {
        if (string.Equals(e.FullPath, _activeShaderPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(e.FullPath), "_common.hlsli", StringComparison.OrdinalIgnoreCase))
            _shaderDirty = true;
    }

    private void ReloadShader()
    {
        _shaderDirty = false;
        try
        {
            string source = File.ReadAllText(_activeShaderPath);
            string? commonPath = FindCommonFile(_activeShaderPath);
            if (commonPath != null)
                source = source.Replace("#include \"_common.hlsli\"", File.ReadAllText(commonPath), StringComparison.Ordinal);

            var blob = Compiler.Compile(source, "main", _activeShaderPath, "ps_5_0");
            ID3D11PixelShader replacement = _device.CreatePixelShader(blob.ToArray());
            _scenePs?.Dispose();
            _scenePs = replacement;
            Status = $"Ready: {Path.GetFileName(_activeShaderPath)}";
        }
        catch (Exception ex)
        {
            Status = $"SHADER ERROR: {Path.GetFileName(_activeShaderPath)} - {FirstLine(ex.Message)}";
            // Keep the last valid shader on screen while the file is being edited.
        }
    }

    private static string? FindCommonFile(string shaderPath)
    {
        string sibling = Path.Combine(Path.GetDirectoryName(shaderPath)!, "_common.hlsli");
        if (File.Exists(sibling)) return sibling;

        for (DirectoryInfo? directory = new(AppContext.BaseDirectory);
             directory != null;
             directory = directory.Parent)
        {
            string canonical = Path.Combine(directory.FullName, "XboxMusicPlayer", "Visualizer", "Scenes", "_common.hlsli");
            if (File.Exists(canonical)) return canonical;
        }

        return null;
    }

    private void ReportAdapter()
    {
        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        string description = adapter.Description.Description;
        bool software = description.Contains("Microsoft Basic Render Driver", StringComparison.OrdinalIgnoreCase) ||
                        description.Contains("Software", StringComparison.OrdinalIgnoreCase);
        Status = software ? $"Software adapter: {description}" : $"GPU: {description}";
    }

    private static string FirstLine(string message)
    {
        int newline = message.IndexOfAny(new[] { '\r', '\n' });
        return newline >= 0 ? message[..newline] : message;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _scenePs?.Dispose();
        _fullscreenVs?.Dispose();
        _linearClampSampler?.Dispose();
        _constantBuffer?.Dispose();
        _spectrumSrv?.Dispose();
        _spectrumTexture?.Dispose();
        for (int i = 0; i < 2; i++)
        {
            _frameSrvs[i]?.Dispose();
            _frameRtvs[i]?.Dispose();
            _frameBuffers[i]?.Dispose();
        }
        _backBufferRtv?.Dispose();
        _swapChain?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
    }
}
