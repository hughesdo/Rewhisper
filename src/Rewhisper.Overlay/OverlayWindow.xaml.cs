using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Wpf;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Audio;

namespace Rewhisper.Overlay;

/// <summary>
/// The Waveform overlay (§6): a borderless, always-on-top, click-through, transparent WPF
/// window in the lower-right, hosting an OpenTK GL surface that runs the two-buffer feedback
/// pipeline. Concrete <see cref="IWaveformRenderer"/> so the whole renderer can be swapped.
///
/// GL work happens only inside <see cref="OnRender"/> (context current on the UI thread).
/// The public interface methods are thread-safe: audio frames land in a lock-guarded builder
/// and state/visibility changes are marshaled to the UI thread.
/// </summary>
public partial class OverlayWindow : Window, IWaveformRenderer
{
    private readonly AudioTextureBuilder _audio = new();
    private readonly GLWpfControl _glControl;
    private OverlayState _state = OverlayState.Hidden;

    // GL resources (created lazily on first render).
    private bool _glReady;
    private int _vao;
    private int _audioTex;
    private readonly int[] _fbo = new int[2];
    private readonly int[] _tex = new int[2];
    private int _src, _dst = 1;
    private int _fboWidth, _fboHeight;
    private int _frame;
    private ShaderProgram? _bufferA;
    private ShaderProgram? _image;
    private readonly DateTime _start = DateTime.UtcNow;

    public OverlayWindow()
    {
        InitializeComponent();
        _glControl = new GLWpfControl();
        _glControl.Render += OnRender;
        Root.Children.Add(_glControl);
        _glControl.Start(new GLWpfControlSettings { MajorVersion = 3, MinorVersion = 3, RenderContinuously = true });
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
        if (state == OverlayState.Hidden) Hide();
        else Show();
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
        int w = Math.Max(1, (int)GLControlWidth());
        int h = Math.Max(1, (int)GLControlHeight());

        EnsureGl();
        EnsureFramebuffers(w, h);

        float time = (float)(DateTime.UtcNow - _start).TotalSeconds;
        UploadAudioTexture();

        // Pass 1: Buffer A (feedback). iChannel0 = previous Buffer A, iChannel1 = audio.
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[_dst]);
        GL.Viewport(0, 0, w, h);
        _bufferA!.Use();
        BindTexture(0, _tex[_src]);
        BindTexture(1, _audioTex);
        SetCommonUniforms(_bufferA, w, h, time);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

        // Pass 2: Image to the GLWpfControl framebuffer. iChannel0 = Buffer A (current).
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, screenFbo);
        GL.Viewport(0, 0, w, h);
        GL.ClearColor(0f, 0f, 0f, 0f);
        GL.Clear(ClearBufferMask.ColorBufferBit);
        _image!.Use();
        BindTexture(0, _tex[_dst]);
        SetCommonUniforms(_image, w, h, time);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

        (_src, _dst) = (_dst, _src);
        _frame++;
    }

    private void SetCommonUniforms(ShaderProgram p, int w, int h, float time)
    {
        GL.Uniform3(p.Uniform("iResolution"), w, h, 1f);
        GL.Uniform1(p.Uniform("iTime"), time);
        GL.Uniform1(p.Uniform("iFrame"), _frame);
        GL.Uniform1(p.Uniform("iState"), (int)_state);
        GL.Uniform1(p.Uniform("iChannel0"), 0);
        GL.Uniform1(p.Uniform("iChannel1"), 1);
        int cr = p.Uniform("iChannelResolution[0]");
        if (cr >= 0)
        {
            GL.Uniform3(cr, w, h, 1f);
            GL.Uniform3(p.Uniform("iChannelResolution[1]"), (float)AudioTextureBuilder.Width, AudioTextureBuilder.Height, 1f);
        }
    }

    private static void BindTexture(int unit, int tex)
    {
        GL.ActiveTexture(TextureUnit.Texture0 + unit);
        GL.BindTexture(TextureTarget.Texture2D, tex);
    }

    private void EnsureGl()
    {
        if (_glReady) return;
        _vao = GL.GenVertexArray();
        GL.BindVertexArray(_vao);

        _bufferA = new ShaderProgram(ShaderSources.Vertex, ShaderProgram.WrapShaderToy(ShaderSources.BufferABody));
        _image = new ShaderProgram(ShaderSources.Vertex, ShaderProgram.WrapShaderToy(ShaderSources.ImageBody));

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

    private void EnsureFramebuffers(int w, int h)
    {
        if (_fboWidth == w && _fboHeight == h && _tex[0] != 0) return;

        for (int i = 0; i < 2; i++)
        {
            if (_tex[i] != 0) GL.DeleteTexture(_tex[i]);
            if (_fbo[i] != 0) GL.DeleteFramebuffer(_fbo[i]);

            _tex[i] = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, _tex[i]);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            _fbo[i] = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[i]);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, _tex[i], 0);
            GL.Clear(ClearBufferMask.ColorBufferBit);
        }
        _fboWidth = w; _fboHeight = h;
    }

    private void UploadAudioTexture()
    {
        byte[] data = _audio.Build();
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        GL.BindTexture(TextureTarget.Texture2D, _audioTex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8,
            AudioTextureBuilder.Width, AudioTextureBuilder.Height, 0,
            PixelFormat.Red, PixelType.UnsignedByte, data);
    }

    private double GLControlWidth() => _glControl.ActualWidth > 0 ? _glControl.ActualWidth : Width;
    private double GLControlHeight() => _glControl.ActualHeight > 0 ? _glControl.ActualHeight : Height;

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
            _bufferA?.Dispose();
            _image?.Dispose();
            if (_audioTex != 0) GL.DeleteTexture(_audioTex);
            for (int i = 0; i < 2; i++)
            {
                if (_tex[i] != 0) GL.DeleteTexture(_tex[i]);
                if (_fbo[i] != 0) GL.DeleteFramebuffer(_fbo[i]);
            }
            Close();
        });
    }
}
