using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Ripetitore;

/// <summary>
/// Città cyberpunk in ray marching (ray tracing su campi di distanza) eseguita sulla GPU come pixel shader.
/// Raggio primario + rimbalzo riflesso sull'asfalto bagnato, alone volumetrico dei neon, nebbia, pioggia.
/// Lo shader HLSL viene compilato all'avvio con d3dcompiler_47.dll di Windows.
/// </summary>
public sealed class CityEffect : ShaderEffect
{
    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(CityEffect), 0);
    public static readonly DependencyProperty ParamsProperty =
        DependencyProperty.Register("Params", typeof(Point4D), typeof(CityEffect),
            new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register("Size", typeof(Point4D), typeof(CityEffect),
            new UIPropertyMetadata(new Point4D(1, 1, 0, 0), PixelShaderConstantCallback(1)));

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    /// <summary>x = tempo, y = rabbia 0..1, z/w = mouse -1..1</summary>
    public Point4D Params { get => (Point4D)GetValue(ParamsProperty); set => SetValue(ParamsProperty, value); }
    /// <summary>x = larghezza, y = altezza, z = boost velocità</summary>
    public Point4D Size { get => (Point4D)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    public static string? LastError;

    private CityEffect(PixelShader ps)
    {
        PixelShader = ps;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(ParamsProperty);
        UpdateShaderValue(SizeProperty);
    }

    public static CityEffect? TryCreate()
    {
        try
        {
            var bytes = Compile(Hlsl, "main", "ps_3_0");
            var ps = new PixelShader();
            ps.SetStreamSource(new MemoryStream(bytes));
            return new CityEffect(ps);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ripetitore_shader.log"), ex.ToString()); } catch { }
            return null;
        }
    }

    // ---------------- Compilatore ----------------

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3DBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] UIntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.Winapi)]
    private static extern int D3DCompile(byte[] src, UIntPtr len,
        [MarshalAs(UnmanagedType.LPStr)] string? name, IntPtr defines, IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags1, uint flags2, out ID3DBlob? code, out ID3DBlob? errors);

    internal static byte[] Compile(string src, string entry, string target)
    {
        var s = Encoding.ASCII.GetBytes(src);
        const uint OptimizationLevel3 = 1 << 15;
        var hr = D3DCompile(s, (UIntPtr)s.Length, "city.hlsl", IntPtr.Zero, IntPtr.Zero, entry, target,
            OptimizationLevel3, 0, out var code, out var errors);
        if (hr < 0 || code == null)
        {
            var msg = errors != null ? Marshal.PtrToStringAnsi(errors.GetBufferPointer(), (int)errors.GetBufferSize()) : $"HRESULT {hr:X}";
            throw new InvalidOperationException("Shader: " + msg);
        }
        var bytes = new byte[(int)code.GetBufferSize()];
        Marshal.Copy(code.GetBufferPointer(), bytes, 0, bytes.Length);
        return bytes;
    }

    // ---------------- Shader ----------------

    private const string Hlsl = @"
sampler2D input : register(s0);
float4 P0 : register(c0);   // tempo, rabbia, mouseX, mouseY
float4 P1 : register(c1);   // larghezza, altezza, boost

float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

float3 pal(float h)
{
    float3 cyan = float3(0.0, 0.94, 1.0);
    float3 mag  = float3(1.0, 0.0, 0.42);
    float3 yel  = float3(0.99, 0.90, 0.04);
    return h < 0.4 ? cyan : (h < 0.75 ? mag : yel);
}

float box(float3 p, float3 b)
{
    float3 q = abs(p) - b;
    return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
}

// Centro della sfera cromata più vicina (una ogni 14 unità, fluttua sopra la strada)
float3 orb(float z)
{
    float sid = floor((z + 7.0) / 14.0);
    float sx = hash(float2(sid, 4.4)) > 0.5 ? 1.9 : -1.9;
    return float3(sx + sin(P0.x * 0.7 + sid) * 0.4, 4.9 + sin(P0.x * 1.3 + sid * 2.0) * 0.5, sid * 14.0);
}

// x = distanza, y = materiale (0 strada, 1 palazzo, 2 sfondo, 3 neon), z = distanza dal neon, w = colore neon
float4 map(float3 p)
{
    float side = p.x < 0.0 ? -1.0 : 1.0;
    float3 q = float3(abs(p.x), p.y, p.z);

    float id = floor(q.z / 5.0);
    float r1 = hash(float2(id, side));
    float r2 = hash(float2(id + 3.1, side));
    float h  = 6.0 + r1 * 22.0;
    float w  = 1.4 + r2;
    float lz = frac(q.z / 5.0) * 5.0 - 2.5;
    float d1 = box(float3(q.x - 5.0 - w, q.y - h * 0.5, lz), float3(w, h * 0.5, 2.1));

    float id2 = floor(q.z / 9.0);
    float h2  = 20.0 + hash(float2(id2, side + 5.0)) * 45.0;
    float d2  = box(float3(q.x - 17.0, q.y - h2 * 0.5, frac(q.z / 9.0) * 9.0 - 4.5), float3(4.0, h2 * 0.5, 3.6));

    float dv = max(length(float2(q.x - 4.93, abs(lz) - 2.1)), q.y - h);
    float hs = 2.5 + floor(r1 * 4.0) * 2.0;
    float dh = max(length(float2(q.x - 4.93, q.y - hs)), abs(lz) - 2.1);
    float dn = min(dv, dh) + (r2 > 0.3 ? 0.0 : 100.0);

    float4 res = float4(p.y, 0.0, dn, hash(float2(id + 9.7, side)));
    if (d1 < res.x) { res.x = d1; res.y = 1.0; }
    if (d2 < res.x) { res.x = d2; res.y = 2.0; }
    if (dn - 0.045 < res.x) { res.x = dn - 0.045; res.y = 3.0; }
    float ds = length(p - orb(p.z)) - 1.15;
    if (ds < res.x) { res.x = ds; res.y = 4.0; }
    return res;
}

// Normale analitica per ogni materiale (serve ai rimbalzi riflessi)
float3 normalAt(float3 p, float m, float T)
{
    if (m > 3.5) return normalize(p - orb(p.z));
    float side = p.x < 0.0 ? -1.0 : 1.0;
    if (m < 0.5)
    {
        // onde lente + cerchi delle gocce che cadono nelle pozzanghere
        float2 cp = p.xz * 0.9;
        float2 ci = floor(cp);
        float2 f = frac(cp) - 0.5 - (float2(hash(ci + 1.3), hash(ci + 2.7)) - 0.5) * 0.4;
        float dd = length(f) + 0.0001;
        float age = frac(T * 0.9 + hash(ci));
        float rr = sin(dd * 60.0 - age * 38.0) * exp(-age * 4.0) * saturate(1.0 - dd * 2.2) * 0.12;
        return normalize(float3(sin(p.x * 9.0 + T * 3.0) * 0.02 + sin(p.z * 17.0 - T * 5.0) * 0.01 + f.x / dd * rr, 1.0,
                                cos(p.z * 7.0 + p.x * 3.0 - T * 2.0) * 0.02 + f.y / dd * rr));
    }
    float3 q = float3(abs(p.x), p.y, p.z);
    float id = floor(q.z / 5.0);
    float h  = 6.0 + hash(float2(id, side)) * 22.0;
    float w  = 1.4 + hash(float2(id + 3.1, side));
    float3 l = float3(q.x - 5.0 - w, q.y - h * 0.5, frac(q.z / 5.0) * 5.0 - 2.5);
    float3 a = abs(l) / float3(w, h * 0.5, 2.1);
    if (a.x > a.y && a.x > a.z) return float3(sign(l.x) * side, 0.0, 0.0);
    if (a.y > a.z) return float3(0.0, sign(l.y), 0.0);
    return float3(0.0, 0.0, sign(l.z));
}

float3 shade(float3 p, float3 rd, float m, float T)
{
    float side = p.x < 0.0 ? -1.0 : 1.0;
    float3 q = float3(abs(p.x), p.y, p.z);
    float id = floor(q.z / 5.0);
    float r1 = hash(float2(id, side));
    float r2 = hash(float2(id + 3.1, side));

    if (m > 3.5) return float3(0.012, 0.012, 0.018);
    if (m > 2.5) return pal(hash(float2(id + 9.7, side))) * 3.5;

    if (m < 0.5)
    {
        float3 c = q.x > 3.6 ? float3(0.035, 0.035, 0.045) : float3(0.018, 0.018, 0.026);
        float lane = step(abs(p.x), 0.07) * step(frac(p.z * 0.2), 0.5);
        float edge = step(abs(q.x - 3.45), 0.05);
        return c + float3(1.0, 0.86, 0.1) * lane * 1.4 + float3(0.0, 0.9, 1.0) * edge * 0.6;
    }

    float2 uv; float cell; float thr;
    if (m < 1.5)
    {
        float w = 1.4 + r2;
        float lz = frac(q.z / 5.0) * 5.0 - 2.5;
        float frontFace = step(q.x, 5.02);
        uv = frontFace > 0.5 ? float2(lz, q.y) : float2(q.x, q.y);
        cell = id;
        thr = 0.6;

        // Pubblicità olografica animata
        float hs = 2.5 + floor(r1 * 4.0) * 2.0;
        if (r1 > 0.45 && frontFace > 0.5 && q.y > hs + 0.6 && q.y < hs + 3.6 && abs(lz) < 1.7)
        {
            float stripe = 0.55 + 0.45 * sin(lz * 9.0 + q.y * 4.0 - T * 5.0);
            float scan = 0.7 + 0.3 * step(0.5, frac(q.y * 12.0 - T * 2.0));
            return pal(frac(r2 * 7.0)) * stripe * scan * 1.6;
        }
    }
    else
    {
        uv = float2(p.z * 0.9 + q.x, p.y);
        cell = floor(q.z / 9.0) + 50.0;
        thr = 0.7;
    }

    float2 g  = frac(uv * float2(2.4, 1.5));
    float2 ci = floor(uv * float2(2.4, 1.5));
    float win = step(0.18, g.x) * step(g.x, 0.82) * step(0.22, g.y) * step(g.y, 0.78);
    float hv  = hash(ci + cell * 7.31 + side);
    float lit = step(thr, hv) * (0.85 + 0.15 * sin(T * 3.0 + hv * 40.0));
    float3 wc = lerp(float3(1.0, 0.55, 0.22), float3(0.25, 0.8, 1.0), hash(ci + 2.0));
    float3 base = float3(0.012, 0.012, 0.02) + float3(0.05, 0.0, 0.04) * saturate(1.0 - p.y * 0.08);
    return base + win * lit * wc * (m < 1.5 ? 2.2 : 1.2);
}

// Auto volanti: fari bianchi/ciano davanti, stop rossi dietro, scie allungate
float3 traffic(float3 ro, float3 rd, float tmax, float T)
{
    float3 g = 0.0;
    [loop] for (int k = 0; k < 16; k++)
    {
        float fk = k;
        float r = hash(float2(fk, 8.1));
        float dir = r > 0.5 ? 1.0 : -1.0;
        float3 c = float3((hash(float2(fk, 2.2)) - 0.5) * 7.0,
                          6.5 + fk * 0.9,
                          P1.z - 30.0 + frac(r * 7.0 + T * (10.0 + r * 12.0) * dir / 170.0) * 170.0);
        float tp = dot(c - ro, rd);
        if (tp > 0.0 && tp < tmax)
        {
            float3 cp = ro + rd * tp - c;
            cp.z *= 0.1;
            float d2 = dot(cp, cp);
            g += (dir > 0.0 ? float3(0.7, 0.95, 1.0) : float3(1.0, 0.08, 0.15)) * 0.0035 / (d2 + 0.0025);
        }
    }
    return g;
}

// Fari di ricerca che spazzano il cielo
float3 beams(float3 ro, float3 rd, float T)
{
    float3 g = 0.0;
    [loop] for (int k = 0; k < 2; k++)
    {
        float sd = k == 0 ? -1.0 : 1.0;
        float3 bo = float3(sd * 14.0, 0.0, P1.z + 70.0);
        float3 bd = normalize(float3(sin(T * 0.45 + sd) * 0.5 - sd * 0.2, 1.0, cos(T * 0.3 + sd) * 0.3));
        float3 cr = cross(rd, bd);
        float d = abs(dot(cr, bo - ro)) / (length(cr) + 0.0001);
        g += (k == 0 ? float3(0.0, 0.9, 1.0) : float3(1.0, 0.0, 0.5)) * exp(-d * 0.35) * 0.06;
    }
    return g;
}

// Ologramma gigante della megacorp nel cielo
float3 skyHolo(float3 ro, float3 rd, float T)
{
    if (rd.z <= 0.05) return 0.0;
    float tp = (P1.z + 220.0 - ro.z) / rd.z;
    float2 hp = (ro + rd * tp).xy - float2(0.0, 85.0);
    float r = length(hp);
    float a = atan2(hp.y, hp.x);
    float flick = 0.75 + 0.25 * sin(T * 23.0) * sin(T * 7.0);
    float ring1 = exp(-abs(r - 60.0) * 0.5);
    float ring2 = exp(-abs(r - 46.0) * 0.8) * step(0.45, frac(a / 6.2832 * 18.0 + T * 0.15));
    float hex = exp(-abs(r * cos(fmod(a + T * 0.3 + 10.0, 1.0472) - 0.5236) - 28.0) * 0.9);
    float eye = exp(-abs(r - 9.0 - sin(T * 2.0) * 2.0) * 1.2);
    return (float3(0.0, 0.9, 1.0) * ring1 + float3(1.0, 0.0, 0.45) * ring2 + float3(0.99, 0.9, 0.05) * (hex + eye)) * 0.55 * flick;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float T = P0.x;
    float A = P0.y;
    float aspect = P1.x / P1.y;
    float2 s = (uv * 2.0 - 1.0) * float2(aspect, -1.0);

    float shake = A * 0.08;
    float3 ro = float3(P0.z * 1.3 + sin(T * 0.13) * 0.9 + sin(T * 40.0) * shake,
                       2.3 + sin(T * 0.31) * 0.25 - P0.w * 0.7 + cos(T * 37.0) * shake,
                       P1.z);
    float3 ta = ro + float3(sin(T * 0.1) * 0.35 + P0.z * 0.45, -0.12 - P0.w * 0.25, 1.0);
    float3 fw = normalize(ta - ro);
    float3 rt = normalize(cross(float3(sin(T * 0.07) * 0.05, 1.0, 0.0), fw));
    float3 up = cross(fw, rt);
    float3 rd = normalize(s.x * rt + s.y * up + 1.5 * fw);

    float3 col = 0.0;
    float3 thrp = 1.0;

    // Ray tracing con fino a 3 rimbalzi: asfalto bagnato, sfere cromate, vetrate
    [loop] for (int b = 0; b < 3; b++)
    {
        if (thrp.x + thrp.y + thrp.z < 0.02) break;
        float t = 0.05;
        float4 h = 0.0;
        float hit = 0.0;
        float3 glow = 0.0;
        float maxT = b == 0 ? 140.0 : 70.0;
        int maxI = b == 0 ? 130 : 60;

        [loop] for (int i = 0; i < 130; i++)
        {
            if (i >= maxI) break;
            h = map(ro + rd * t);
            glow += pal(h.w) * exp(-h.z * 6.0) * 0.016;
            if (h.x < 0.002 * t) { hit = 1.0; break; }
            t += h.x * 0.8;
            if (t > maxT) break;
        }
        if (hit < 0.5 && t < maxT && h.x < 0.1) hit = 1.0;

        float3 p = ro + rd * t;
        float3 c;
        if (hit > 0.5) c = shade(p, rd, h.y, T);
        else
        {
            c = lerp(float3(0.06, 0.008, 0.06), float3(0.003, 0.005, 0.015), saturate(rd.y * 2.2));
            c += float3(0.0, 0.5, 0.6) * pow(saturate(1.0 - abs(rd.y - 0.05) * 6.0), 6.0) * 0.08;
            c += skyHolo(ro, rd, T);
            c += float3(0.45, 0.5, 0.8) * P1.w * saturate(rd.y * 3.0 + 0.3);
        }

        float3 fogc = lerp(float3(0.07, 0.008, 0.065), float3(0.004, 0.03, 0.06), saturate(p.y * 0.045 + rd.y));
        c = lerp(c, fogc, 1.0 - exp(-t * 0.014));
        c += glow + traffic(ro, rd, t, T);
        if (b == 0) c += beams(ro, rd, T);
        c += P1.w * 0.04;
        col += thrp * c;

        float m = h.y;
        if (hit > 0.5 && (m < 0.5 || m > 3.5 || m < 1.5))
        {
            float3 n = normalAt(p, m, T);
            float fr = pow(1.0 - saturate(dot(-rd, n)), 4.0);
            if (m > 3.5)
            {
                // sfera cromata: specchio quasi perfetto, leggermente iridescente
                thrp *= lerp(float3(0.75, 0.8, 0.95), float3(1.0, 0.85, 1.0), fr);
            }
            else if (m < 0.5)
            {
                float puddle = smoothstep(0.35, 0.65, hash(floor(p.xz * 0.7)) * 0.6 + 0.4 * sin(p.x * 1.3) * sin(p.z * 0.9));
                thrp *= (0.15 + 0.85 * fr) * lerp(0.45, 1.0, puddle);
            }
            else
            {
                // vetrate dei palazzi: riflesso di Fresnel
                thrp *= 0.06 + 0.6 * fr;
            }
            ro = p + n * 0.03;
            rd = reflect(rd, n);
        }
        else thrp = 0.0;
    }

    // Pioggia
    float2 ru = float2(uv.x + uv.y * 0.12, uv.y);
    float colx = floor(ru.x * 420.0);
    float rh = hash(float2(colx, 1.7));
    float drop = step(0.975, frac(ru.y * (0.8 + rh) + T * (1.6 + rh * 1.4) + rh * 10.0)) * step(frac(ru.x * 420.0), 0.25);
    col += float3(0.6, 0.75, 1.0) * drop * step(0.6, rh) * 0.18;

    // Rabbia: tutto rosso
    float lum = dot(col, float3(0.3, 0.55, 0.15));
    col = lerp(col, float3(lum * 2.2, lum * 0.12, lum * 0.08), A);

    // Tone mapping, gamma, grana, vignetta
    col = col / (1.0 + col);
    col = pow(saturate(col), 0.8);
    col += (hash(uv * P1.xy + frac(T) * 91.0) - 0.5) * 0.035;
    float2 vv = uv * 2.0 - 1.0;
    col *= 1.0 - dot(vv, vv) * 0.22;
    return float4(col, 1.0);
}
";
}
