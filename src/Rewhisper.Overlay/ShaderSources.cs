namespace Rewhisper.Overlay;

/// <summary>
/// The Waveform overlay shader (§6). A single-pass raymarch that reads the live mic audio
/// texture from iChannel0 and colors each step with a cosine palette. The original floor
/// mirror / reflection has been removed (the reflection coordinate and its softening terms
/// are gone); the raymarch, cosine palette, mic-driven displacement, and tanh tonemap remain.
/// The palette is parameterized by the uPhase / uTint uniforms so the tray can switch schemes.
/// </summary>
public static class ShaderSources
{
    public const string Vertex =
        "#version 330 core\n" +
        "const vec2 verts[3] = vec2[3](vec2(-1.0,-1.0), vec2(3.0,-1.0), vec2(-1.0,3.0));\n" +
        "void main(){ gl_Position = vec4(verts[gl_VertexID], 0.0, 1.0); }\n";

    // Single-pass Waveform. iChannel0 = live mic audio texture (512x2). Palette via uPhase/uTint.
    public const string MainBody = @"
void mainImage(out vec4 O, vec2 I)
{
    // Raymarch iterator, step distance, depth
    float i, d, z;
    // Clear fragcolor and raymarch 90 steps
    for(O *= i; i++ < 9e1;
    // Pick color and attenuate (cosine palette: tint * scheme)
    O += uTint * (cos(z*.5 + iTime + uPhase) + 1.3) / d / z)
    {
        // Raymarch sample point
        vec3 R = iResolution.xyy,
         p = z * normalize(vec3(I+I,0) - R);
        // Shift camera
        ++p;
        // Music: displace by the live mic waveform (floor mirror removed)
        p.y += -4.0 * texture(iChannel0, vec2((p.x+6.5)/15.0, (-p.z-3.0)*5e1/R.y)).r;
        // Step forward
        z += d = .1 * (abs(p.y) + max(d = p.z+3.0, -d*.1));
    }
    // Tanh tonemapping
    O = tanh(O / 9e2);
}";
}
