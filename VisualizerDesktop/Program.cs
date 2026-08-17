using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Lanternfish.VisualizerPreview;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new PreviewForm(args.FirstOrDefault()));
    }
}

internal sealed class PreviewForm : Form
{
    private readonly string? _initialPath;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Stopwatch _frameClock = new();

    private VisualizerHost? _host;
    private LoopbackAudio? _audio;
    private string? _activePath;
    private double _lastTime;
    private double _sceneTime;
    private bool _paused;
    private bool _fullscreen;
    private FormBorderStyle _savedBorderStyle;
    private Rectangle _savedBounds;

    public PreviewForm(string? initialPath)
    {
        _initialPath = string.IsNullOrWhiteSpace(initialPath) ? null : Path.GetFullPath(initialPath);
        Text = "Lanternfish Visualizer Preview";
        BackColor = Color.Black;
        ClientSize = new Size(1280, 720);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AllowDrop = true;

        Resize += (_, _) => _host?.Resize(ClientSize.Width, ClientSize.Height);
        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;
        KeyDown += OnKeyDown;
        FormClosing += OnFormClosing;
        _timer.Tick += (_, _) => RenderFrame();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        try
        {
            string? path = _initialPath;
            if (path == null || !File.Exists(path))
                path = ChooseScene();
            if (path == null)
            {
                Close();
                return;
            }

            _activePath = path;
            _host = new VisualizerHost(this, path);
            _audio = new LoopbackAudio();
            _audio.Start();
            _timer.Start();
            UpdateTitle(0.0);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Visualizer preview could not start",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private void RenderFrame()
    {
        if (_host == null || _audio == null || _activePath == null) return;

        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTime, 0.0, 0.1);
        _lastTime = now;
        if (!_paused) _sceneTime += dt;

        _audio.Update(dt);
        var pipeline = _audio.Pipeline;
        var shelf = pipeline.Shelf;
        var loudness = pipeline.Loudness;
        var constants = new SceneConstants
        {
            ResolutionX = ClientSize.Width,
            ResolutionY = ClientSize.Height,
            Time = (float)_sceneTime,
            DeltaTime = _paused ? 0.0f : (float)dt,
            Bass = pipeline.Bass,
            Mid = pipeline.Mid,
            Treble = pipeline.Treble,
            Level = pipeline.Level,
            Beat = 0.0f,
            BeatTime = 0.0f,
            ShelfPos = shelf.ShelfPos,
            ShelfLevel = shelf.ShelfLevel,
            ShelfIndex = shelf.ShelfIndex,
            ShelfAge = shelf.ShelfAge,
            ShelfJump = shelf.ShelfJump,
            Headroom = shelf.Headroom,
            LoudnessMomentary = loudness.Momentary,
            LoudnessShort = loudness.ShortTerm,
            Punch = loudness.Punch,
            Pad1 = 0.0f,
        };

        _frameClock.Restart();
        _host.UpdateAndRender(constants, pipeline.Bands);
        UpdateTitle(_frameClock.Elapsed.TotalMilliseconds);
    }

    private void UpdateTitle(double frameMs)
    {
        if (_activePath == null) return;
        string paused = _paused ? " | PAUSED" : "";
        string device = _audio == null ? "starting audio" : _audio.DeviceName;
        string status = _host == null ? "starting renderer" : _host.Status;
        Text = $"Lanternfish Visualizer | {Path.GetFileName(_activePath)} | {device} | {frameMs:F1} ms | {status}{paused}";
    }

    private string? ChooseScene()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "HLSL shaders (*.hlsl)|*.hlsl|All files (*.*)|*.*",
            InitialDirectory = ResolveScenesDirectory(),
            Title = "Open visualizer shader",
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.O)
        {
            string? path = ChooseScene();
            if (path != null) LoadScene(path);
            return;
        }

        if (e.KeyCode == Keys.P)
        {
            _paused = !_paused;
            return;
        }

        if (e.KeyCode == Keys.F11)
        {
            ToggleFullscreen();
            return;
        }

        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
        {
            string[] scenes = DiscoverScenes();
            if (scenes.Length == 0 || _activePath == null) return;

            int index = Array.IndexOf(scenes, _activePath);
            if (index < 0) index = 0;
            index = e.KeyCode == Keys.Left
                ? (index - 1 + scenes.Length) % scenes.Length
                : (index + 1) % scenes.Length;
            LoadScene(scenes[index]);
        }
    }

    private void LoadScene(string path)
    {
        _activePath = Path.GetFullPath(path);
        _host?.ChangeScene(_activePath);
        UpdateTitle(0.0);
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 &&
            string.Equals(Path.GetExtension(files[0]), ".hlsl", StringComparison.OrdinalIgnoreCase))
            LoadScene(files[0]);
    }

    private void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _savedBorderStyle = FormBorderStyle;
            _savedBounds = Bounds;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            _fullscreen = true;
        }
        else
        {
            WindowState = FormWindowState.Normal;
            FormBorderStyle = _savedBorderStyle;
            Bounds = _savedBounds;
            _fullscreen = false;
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        _timer.Stop();
        _audio?.Dispose();
        _host?.Dispose();
    }

    private string[] DiscoverScenes()
    {
        string directory = _activePath == null
            ? ResolveScenesDirectory()
            : Path.GetDirectoryName(_activePath)!;
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*.hlsl")
                .Where(path => !Path.GetFileName(path).StartsWith("_", StringComparison.Ordinal))
                .Select(Path.GetFullPath)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : Array.Empty<string>();
    }

    private static string ResolveScenesDirectory()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory);
             directory != null;
             directory = directory.Parent)
        {
            string canonical = Path.Combine(directory.FullName, "XboxMusicPlayer", "Visualizer", "Scenes");
            if (Directory.Exists(canonical)) return canonical;

            string sibling = Path.Combine(directory.FullName, "scenes");
            if (Directory.Exists(sibling)) return sibling;
        }

        return AppContext.BaseDirectory;
    }
}
