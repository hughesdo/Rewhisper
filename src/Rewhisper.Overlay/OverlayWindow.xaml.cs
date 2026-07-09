using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Wpf;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Audio;
using Rewhisper.Core.Models;
using GlPixelFormat = OpenTK.Graphics.OpenGL4.PixelFormat;

namespace Rewhisper.Overlay;

/// <summary>
/// The Waveform overlay (§6): a borderless, always-on-top, click-through, transparent WPF
/// window in the lower-right, hosting an OpenTK GL surface that runs the single-pass Waveform
/// shader. Concrete <see cref="IWaveformRenderer"/> so the whole renderer can be swapped.
///
/// The mic audio texture (iChannel0) is the reactivity source. When not Listening, a gentle
/// synthetic waveform animates the shader so Warming up / Processing still show life. GL work
/// happens only inside the render callback (context current on the UI thread); the public
/// interface methods are thread-safe.
/// </summary>
public partial class OverlayWindow : Window, IWaveformRenderer
{
    private readonly AudioTextureBuilder _audio = new();
    private readonly GLWpfControl _glControl;
    private OverlayState _state = OverlayState.Hidden;

    // Selected palette (RGBA phase + tint), applied as shader uniforms.
    private float[] _phase = OverlayPalettes.Default.Phase;
    private float[] _tint = OverlayPalettes.Default.Tint;

    private bool _glReady;
    private int _vao;
    private int _audioTex;
    private int _frame;
    private ShaderProgram? _program;
    private readonly DateTime _start = DateTime.UtcNow;

    // Task 2: pipeline status overlay (animated stage label + step/total elapsed timers).
    private readonly DispatcherTimer _statusTimer;
    private readonly List<TextBlock> _letters = new();
    private string? _stageLabel;
    private DateTime? _stepStart;
    private DateTime? _totalStart;

    public OverlayWindow()
    {
        InitializeComponent();
        _glControl = new GLWpfControl();
        _glControl.Render += OnRender;
        Root.Children.Insert(0, _glControl); // behind StatusLayer so pipeline text composites over it
        _glControl.Start(new GLWpfControlSettings { MajorVersion = 3, MinorVersion = 3, RenderContinuously = true });

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _statusTimer.Tick += (_, _) => TickStatus();
    }

    public OverlayState State => _state;

    /// <summary>GL renderer/version string, set once the context initializes. Diagnostic.</summary>
    public string? GlInfo { get; private set; }

    /// <summary>Frames rendered so far. Used by the startup self-test to prove the loop runs.</summary>
    public int FrameCount => _frame;

    /// <summary>Last GL/shader error, if the pipeline failed. Null on success.</summary>
    public string? LastError { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        MakeClickThrough();
        PlaceLowerRight();
    }

    // --- IWaveformRenderer -------------------------------------------------

    public void SetState(OverlayState state)
    {
        _state = state;
        if (state == OverlayState.Listening) _audio.Reset();
        // Recording (Listening) or Hidden clears any pipeline status: back to waveform-only.
        if (state is OverlayState.Listening or OverlayState.Hidden)
            SetPipelineStatus(null);
        if (state == OverlayState.Hidden) Hide();
        else Show();
    }

    public void SetPalette(OverlayPalette palette)
    {
        _phase = palette.Phase;
        _tint = palette.Tint;
    }

    public void SetPipelineStatus(string? stageLabel) => Dispatcher.BeginInvoke(() =>
    {
        if (stageLabel is null)
        {
            _stageLabel = null;
            _stepStart = _totalStart = null;
            _statusTimer.Stop();
            StatusLayer.Visibility = Visibility.Collapsed;
            return;
        }

        var now = DateTime.UtcNow;
        _totalStart ??= now;               // total spans the whole post-recording pipeline
        if (stageLabel != _stageLabel)      // a new stage: reset the step timer + relabel
        {
            _stageLabel = stageLabel;
            _stepStart = now;
            RebuildLetters(stageLabel);
        }

        StatusLayer.Visibility = Visibility.Visible;
        if (!_statusTimer.IsEnabled) _statusTimer.Start();
        Show();
    });

    private void RebuildLetters(string label)
    {
        LetterPanel.Children.Clear();
        _letters.Clear();
        foreach (char c in label)
        {
            var tb = new TextBlock
            {
                Text = c == ' ' ? " " : c.ToString(),
                Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xFF, 0xFA)),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                RenderTransform = new TranslateTransform(),
            };
            _letters.Add(tb);
            LetterPanel.Children.Add(tb);
        }
    }

    private void TickStatus()
    {
        double t = (DateTime.UtcNow - _start).TotalSeconds;
        // Subtle per-letter vertical wave while the stage is processing (lightweight).
        for (int i = 0; i < _letters.Count; i++)
            if (_letters[i].RenderTransform is TranslateTransform tr)
                tr.Y = 3.5 * Math.Sin(t * 6.0 + i * 0.5);

        if (_stepStart is { } step) StepElapsedText.Text = $"{(DateTime.UtcNow - step).TotalSeconds:0.0}s";
        if (_totalStart is { } total) TotalElapsedText.Text = $"total {(DateTime.UtcNow - total).TotalSeconds:0.0}s";
    }

    public void PushAudioFrame(ReadOnlySpan<float> magnitudes) => _audio.Append(magnitudes);

    public new void Show() => Dispatcher.BeginInvoke(() => { if (!IsVisible) base.Show(); });

    public new void Hide() => Dispatcher.BeginInvoke(() => { if (IsVisible) base.Hide(); });

    // --- GL rendering ------------------------------------------------------

    private void OnRender(TimeSpan delta)
    {
        if (LastError is not null) return; // a failed pipeline must not spam or crash (§12)
        try
        {
            RenderFrame();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            System.Diagnostics.Debug.WriteLine($"[overlay] render failed: {ex}");
        }
    }

    private void RenderFrame()
    {
        int screenFbo = GL.GetInteger(GetPName.FramebufferBinding);
        int w = Math.Max(1, (int)(_glControl.ActualWidth > 0 ? _glControl.ActualWidth : Width));
        int h = Math.Max(1, (int)(_glControl.ActualHeight > 0 ? _glControl.ActualHeight : Height));

        EnsureGl();

        float time = (float)(DateTime.UtcNow - _start).TotalSeconds;

        // Not Listening: synthesize a gentle idle waveform so Warming up / Processing show life.
        if (_state is OverlayState.WarmingUp or OverlayState.Processing)
            FeedIdle(time);

        UploadAudioTexture();

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, screenFbo);
        GL.Viewport(0, 0, w, h);
        GL.ClearColor(0f, 0f, 0f, 0f);
        GL.Clear(ClearBufferMask.ColorBufferBit);

        _program!.Use();
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _audioTex);

        GL.Uniform3(_program.Uniform("iResolution"), w, h, 1f);
        GL.Uniform1(_program.Uniform("iTime"), time);
        GL.Uniform1(_program.Uniform("iFrame"), _frame);
        GL.Uniform1(_program.Uniform("iState"), (int)_state);
        GL.Uniform1(_program.Uniform("iChannel0"), 0);
        GL.Uniform4(_program.Uniform("uPhase"), _phase[0], _phase[1], _phase[2], _phase[3]);
        GL.Uniform4(_program.Uniform("uTint"), _tint[0], _tint[1], _tint[2], _tint[3]);

        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        _frame++;
    }

    private void FeedIdle(float time)
    {
        // Low-amplitude drifting tone; enough to move the shader without reading as speech.
        var frame = new float[256];
        float amp = _state == OverlayState.WarmingUp ? 0.25f : 0.15f;
        for (int i = 0; i < frame.Length; i++)
            frame[i] = amp * (float)Math.Sin(i * 0.15 + time * 4.0) * (0.6f + 0.4f * (float)Math.Sin(time * 1.5));
        _audio.Append(frame);
    }

    private void EnsureGl()
    {
        if (_glReady) return;
        _vao = GL.GenVertexArray();
        GL.BindVertexArray(_vao);

        _program = new ShaderProgram(ShaderSources.Vertex, ShaderProgram.WrapShaderToy(ShaderSources.MainBody));

        GlInfo = $"{GL.GetString(StringName.Renderer)} / GL {GL.GetString(StringName.Version)}";
        System.Diagnostics.Debug.WriteLine($"[overlay] GL init: {GlInfo}");

        _audioTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _audioTex);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        _glReady = true;
    }

    private void UploadAudioTexture()
    {
        byte[] data = _audio.Build();
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _audioTex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8,
            AudioTextureBuilder.Width, AudioTextureBuilder.Height, 0,
            GlPixelFormat.Red, PixelType.UnsignedByte, data);
    }

    // --- Window placement + click-through ---------------------------------

    private void PlaceLowerRight()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - Width - 16;
        Top = wa.Bottom - Height - 16;
    }

    private void MakeClickThrough()
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_LAYERED = 0x80000;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(nint hWnd, int nIndex);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    public void Dispose()
    {
        Dispatcher.Invoke(() =>
        {
            _program?.Dispose();
            if (_audioTex != 0) GL.DeleteTexture(_audioTex);
            if (_vao != 0) GL.DeleteVertexArray(_vao);
            Close();
        });
    }
}
