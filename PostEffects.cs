using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Ripetitore;

/// <summary>Effetto shader generico con un'immagine in ingresso e due vettori di parametri (c0, c1).</summary>
public sealed class SimpleShader : ShaderEffect
{
    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(SimpleShader), 0);
    public static readonly DependencyProperty AProperty =
        DependencyProperty.Register("A", typeof(Point4D), typeof(SimpleShader), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty BProperty =
        DependencyProperty.Register("B", typeof(Point4D), typeof(SimpleShader), new UIPropertyMetadata(new Point4D(1, 1, 0, 0), PixelShaderConstantCallback(1)));

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public Point4D A { get => (Point4D)GetValue(AProperty); set => SetValue(AProperty, value); }
    public Point4D B { get => (Point4D)GetValue(BProperty); set => SetValue(BProperty, value); }

    private SimpleShader(PixelShader ps)
    {
        PixelShader = ps;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(AProperty);
        UpdateShaderValue(BProperty);
    }

    public static SimpleShader? TryCreate(string hlsl, string name)
    {
        try
        {
            var ps = new PixelShader();
            ps.SetStreamSource(new MemoryStream(CityEffect.Compile(hlsl, "main", "ps_3_0")));
            return new SimpleShader(ps);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), $"ripetitore_{name}.log"), ex.ToString()); } catch { }
            return null;
        }
    }
}

public static class PostShaders
{
    private const string Common = @"
sampler2D input : register(s0);
float4 P0 : register(c0);
float4 P1 : register(c1);
float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
";

    /// <summary>
    /// Post-processing della scena: gocce di pioggia sull'obiettivo che rifrangono l'immagine,
    /// bloom (alone sui punti luminosi), aberrazione cromatica, lampo dei fulmini.
    /// P0 = tempo, aberrazione extra, lampo, -   P1 = larghezza, altezza
    /// </summary>
    public const string Lens = Common + @"
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float T = P0.x;
    float aspect = P1.x / P1.y;
    float2 px = 1.0 / P1.xy;

    // Gocce sull'obiettivo: grosse che scivolano, piccole ferme
    float2 off = 0.0;
    float hl = 0.0;
    [unroll] for (int L = 0; L < 2; L++)
    {
        float sc = L == 0 ? 6.0 : 14.0;
        float2 st = uv * float2(sc * aspect, sc);
        float colm = floor(st.x);
        st.y -= L == 0 ? T * (0.04 + hash(float2(colm, 3.0)) * 0.22) : 0.0;
        float2 ci = floor(st);
        float2 f = frac(st) - 0.5;
        float2 cen = (float2(hash(ci), hash(ci + 7.1)) - 0.5) * 0.6;
        float2 dv = (f - cen) * float2(1.0, 1.25);
        float d = length(dv);
        float rad = (L == 0 ? 0.17 : 0.1) * step(L == 0 ? 0.62 : 0.7, hash(ci + 3.3));
        float m = saturate(1.0 - d / max(rad, 0.001)) * step(0.001, rad);
        off += -dv / float2(sc * aspect, sc) * step(0.001, m) * (0.6 + m) * 2.2;
        hl += pow(m, 4.0) * saturate(-dv.y * 6.0) * 0.35;
    }
    float2 u = uv + off;

    // Aberrazione cromatica radiale
    float2 dir = u - 0.5;
    float ca = 0.004 + P0.y * 0.03 + dot(dir, dir) * 0.018;
    float3 c;
    c.r = tex2D(input, u + dir * ca).r;
    c.g = tex2D(input, u).g;
    c.b = tex2D(input, u - dir * ca).b;

    // Bloom a tre anelli
    float3 bl = 0.0;
    [unroll] for (int i = 0; i < 12; i++)
    {
        float a = i * 0.5236 + 0.26;
        float2 o = float2(cos(a), sin(a)) * px;
        bl += max(tex2D(input, u + o * 5.0).rgb - 0.35, 0.0);
        bl += max(tex2D(input, u + o * 14.0).rgb - 0.35, 0.0) * 0.7;
        bl += max(tex2D(input, u + o * 30.0).rgb - 0.35, 0.0) * 0.45;
    }
    c += bl / 12.0 * 1.5 + hl;

    // Effetto velocità: sfocatura radiale verso il centro quando la scena accelera
    float warp = P1.z;
    if (warp > 0.01)
    {
        float3 rb = 0.0;
        [unroll] for (int k = 1; k < 7; k++) rb += tex2D(input, u - dir * k * warp * 0.025).rgb;
        c = lerp(c, rb / 6.0 + bl / 12.0, saturate(warp * 1.4) * saturate(length(dir) * 3.0));
    }

    // Sirena della polizia: bordi dello schermo rosso/blu alternati
    float edge = smoothstep(0.45, 1.05, length((uv - 0.5) * float2(aspect, 1.0)));
    c += (P0.w > 0.0 ? float3(1.0, 0.05, 0.12) : float3(0.1, 0.25, 1.0)) * abs(P0.w) * edge * 0.6;

    c += float3(0.5, 0.55, 0.85) * P0.z * 0.35;
    return float4(c, 1.0);
}
";

    /// <summary>
    /// Glitch digitale su tutta la finestra: righe spostate, blocchi corrotti, separazione RGB, inversione.
    /// P0 = tempo, intensità 0..1   P1 = larghezza, altezza
    /// </summary>
    public const string Glitch = Common + @"
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float g = P0.y;
    if (g < 0.002) return tex2D(input, uv);
    float T = P0.x;
    float fr = floor(T * 24.0);
    float2 u = uv;

    float band = floor(uv.y * 30.0 + fr * 3.7);
    if (hash(float2(band, fr)) < g * 0.45) u.x += (hash(float2(band, 1.3)) - 0.5) * 0.16 * g;

    float2 blk = floor(uv * float2(10.0, 18.0));
    float hk = hash(blk + fr * 1.37);
    if (hk < g * 0.16) u += (float2(hash(blk + 2.0), hash(blk + 5.0)) - 0.5) * 0.06 * g;

    float s = 0.014 * g;
    float4 c = tex2D(input, u);
    c.r = tex2D(input, u + float2(s, 0.0)).r;
    c.b = tex2D(input, u - float2(s, 0.002)).b;

    c.rgb *= 1.0 - g * 0.35 * step(0.5, frac(uv.y * P1.y * 0.5 + T * 60.0));
    if (hash(float2(fr, 9.0)) < g * 0.07) c.rgb = c.a - c.rgb;
    if (hk < g * 0.04) c.rgb = float3(c.a, 0.0, c.a * 0.24) * (hash(blk) > 0.5 ? 1.0 : 0.0) + float3(0.0, c.a * 0.94, c.a) * (hash(blk) > 0.5 ? 0.0 : 1.0);
    return c;
}
";
}
