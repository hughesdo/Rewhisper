using OpenTK.Graphics.OpenGL4;

namespace Rewhisper.Overlay;

/// <summary>
/// A compiled+linked GL program with a small uniform-location cache. Fragment sources are
/// authored ShaderToy-style (a <c>mainImage(out vec4, in vec2)</c> body); see
/// <see cref="WrapShaderToy"/>, which adds the standard header/footer so pasting the XorDev
/// Waveform shader (§6) is a near-copy: its Buffer A body and Image body drop straight in.
/// </summary>
public sealed class ShaderProgram : IDisposable
{
    private readonly int _handle;
    private readonly Dictionary<string, int> _uniforms = new();

    public ShaderProgram(string vertexSource, string fragmentSource)
    {
        int vs = Compile(ShaderType.VertexShader, vertexSource);
        int fs = Compile(ShaderType.FragmentShader, fragmentSource);
        _handle = GL.CreateProgram();
        GL.AttachShader(_handle, vs);
        GL.AttachShader(_handle, fs);
        GL.LinkProgram(_handle);
        GL.GetProgram(_handle, GetProgramParameterName.LinkStatus, out int ok);
        if (ok == 0)
            throw new InvalidOperationException("Shader link failed: " + GL.GetProgramInfoLog(_handle));
        GL.DetachShader(_handle, vs);
        GL.DetachShader(_handle, fs);
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
    }

    public void Use() => GL.UseProgram(_handle);

    public void Dispose() => GL.DeleteProgram(_handle);

    public int Uniform(string name)
    {
        if (!_uniforms.TryGetValue(name, out int loc))
            _uniforms[name] = loc = GL.GetUniformLocation(_handle, name);
        return loc;
    }

    private static int Compile(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int ok);
        if (ok == 0)
            throw new InvalidOperationException($"{type} compile failed: " + GL.GetShaderInfoLog(shader));
        return shader;
    }

    /// <summary>
    /// Wrap a ShaderToy-style body (which defines <c>void mainImage(out vec4 fragColor,
    /// in vec2 fragCoord)</c>) with the standard uniforms + a <c>main()</c> that invokes it.
    /// The overlay is transparent over the desktop, so alpha is derived from the color's
    /// luminance: dark areas become see-through, the bright waveform composites as a glow.
    /// uPhase / uTint drive the selectable color palette (§6).
    /// </summary>
    public static string WrapShaderToy(string body) =>
        "#version 330 core\n" +
        "out vec4 _fragColor;\n" +
        "uniform vec3 iResolution;\n" +
        "uniform float iTime;\n" +
        "uniform int iFrame;\n" +
        "uniform sampler2D iChannel0;\n" +
        "uniform sampler2D iChannel1;\n" +
        "uniform vec3 iChannelResolution[2];\n" +
        "uniform int iState;\n" +
        "uniform vec4 uPhase;\n" +
        "uniform vec4 uTint;\n" +
        body + "\n" +
        "void main(){\n" +
        "  vec4 c = vec4(0.0); mainImage(c, gl_FragCoord.xy);\n" +
        "  float lum = max(c.r, max(c.g, c.b));\n" +
        // Soft alpha floor: the faint raymarch wash on black clamps to fully transparent,
        // so only the waveform shows (no visible box). Tune the 0.05..0.25 range to taste.
        "  float a = smoothstep(0.05, 0.25, lum);\n" +
        // Premultiplied alpha: WPF's D3DImage compositor expects it; avoids dark edge fringe.
        "  _fragColor = vec4(c.rgb * a, a);\n" +
        "}\n";
}
