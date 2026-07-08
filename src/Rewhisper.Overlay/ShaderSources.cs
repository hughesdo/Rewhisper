namespace Rewhisper.Overlay;

/// <summary>
/// Shader bodies for the two-buffer feedback pipeline (§6). The vertex shader is a
/// fullscreen triangle. The two fragment bodies are PLACEHOLDERS proving the pipeline
/// (feedback + mic reactivity + states) end to end; they are meant to be replaced by the
/// XorDev "Waveform" port: paste his Buffer A body into <see cref="BufferABody"/> and his
/// Image body into <see cref="ImageBody"/> (floor mirror/reflection stripped, two-buffer
/// feedback kept). Uniform/channel conventions match ShaderToy so the paste is near-verbatim.
///
/// iState: 0 = Hidden, 1 = WarmingUp, 2 = Listening, 3 = Processing.
/// Buffer A pass: iChannel0 = previous Buffer A (feedback), iChannel1 = audio texture (512x2).
/// Image pass:    iChannel0 = Buffer A (current).
/// </summary>
public static class ShaderSources
{
    public const string Vertex =
        "#version 330 core\n" +
        "const vec2 verts[3] = vec2[3](vec2(-1.0,-1.0), vec2(3.0,-1.0), vec2(-1.0,3.0));\n" +
        "void main(){ gl_Position = vec4(verts[gl_VertexID], 0.0, 1.0); }\n";

    // PLACEHOLDER Buffer A: decayed feedback + a mic-reactive waveform line; a warmup pulse
    // when audio isn't flowing. Replace with the XorDev Buffer A body.
    public const string BufferABody = @"
void mainImage(out vec4 fragColor, in vec2 fragCoord){
    vec2 uv = fragCoord / iResolution.xy;
    vec3 prev = texture(iChannel0, uv).rgb * 0.90;          // two-buffer feedback decay
    float w = texture(iChannel1, vec2(uv.x, 0.75)).r;       // waveform row (y in [0.5,1))
    float centered = (w - 0.5) * 2.0;                       // -1..1
    float line = smoothstep(0.035, 0.0, abs(uv.y - 0.5 - centered * 0.38));
    vec3 teal = vec3(0.05, 0.85, 0.72);
    vec3 col = prev + teal * line;
    if (iState == 1) {                                      // WarmingUp: audio-independent
        float p = 0.5 + 0.5 * sin(iTime * 3.0);
        col += vec3(0.0, 0.45, 0.55) * p * smoothstep(0.55, 0.0, length(uv - 0.5));
    } else if (iState == 3) {                               // Processing: quick shimmer
        col += teal * 0.15 * (0.5 + 0.5 * sin(iTime * 12.0 + uv.x * 20.0));
    }
    fragColor = vec4(col, 1.0);
}";

    // PLACEHOLDER Image: composite Buffer A to screen with alpha = luminance so the overlay
    // is transparent everywhere the waveform isn't. Replace with the XorDev Image body.
    public const string ImageBody = @"
void mainImage(out vec4 fragColor, in vec2 fragCoord){
    vec2 uv = fragCoord / iResolution.xy;
    vec3 c = texture(iChannel0, uv).rgb;
    float a = clamp(max(c.r, max(c.g, c.b)) * 1.2, 0.0, 1.0);
    fragColor = vec4(c, a);
}";
}
