// The glass, worked out for each pixel by the graphics card. All sizes in units, from the corner of the pane.
// Compile: fxc /T ps_3_0 /O3 /E main /Fo Glass.ps Glass.hlsl
float4 Pane : register(c0);  // width, height, how far down the bar goes that this grows out of or 0, -
float4 Box : register(c1);   // left, top, right, bottom of the glass
float4 Form : register(c2);  // corner, width of the round edge, thickness, 1 if it hangs from the top of the screen
float4 Map : register(c3);   // where the picture of what is behind lies: left, top, width, height
float4 Tune : register(c4);  // how quickly the sharp picture gives way to the soft one, how frosted from 0 to 1, more or less smoke, 1 for white instead of smoked
float4 Tone : register(c5);  // a colour in the glass, and how much of it
float4 Fine : register(c6);  // how much of the bend, of the light on the edge and of the shadow; 1 is usual
sampler2D Sharp : register(s1);
sampler2D Soft : register(s2);
sampler2D Wide : register(s3);

// How far away the edge is; below 0 inside. The corners are rounder than a circle.
float Edge(float2 p)
{
    float top = Box.y - 200 * max(Form.w, step(0.5, Pane.z));
    float2 middle = float2(Box.x + Box.z, top + Box.w) / 2, half_ = float2(Box.z - Box.x, Box.w - top) / 2;
    float2 q = abs(p - middle) - half_ + Form.x, a = max(q, 0);
    float corner = pow(pow(max(a.x, 0.0001), 2.3) + pow(max(a.y, 0.0001), 2.3), 1 / 2.3);
    float d = corner + min(max(q.x, q.y), 0) - Form.x;
    if (Pane.z > 0)
    {
        // One piece with the bar: both together, with a soft curve between them. A floating bar has an edge at its top, too.
        float down = p.y - Box.y, bar = down - Pane.z, k = saturate(0.5 + 0.5 * (bar - d) / 12);
        float both = lerp(bar, d, k) - 12 * k * (1 - k);
        return Form.w > 0.5 ? both : max(both, -down);
    }
    // Runs together with the top of the screen, like a drop.
    const float join = 15;
    float y = p.y - Box.y, t = saturate(0.5 + 0.5 * (y - d) / join);
    return lerp(d, lerp(y, d, t) - join * t * (1 - t), Form.w);
}

float3 At(sampler2D s, float2 p) { return tex2Dlod(s, float4((p - Map.xy) / Map.zw, 0, 0)).rgb; }

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = uv * Pane.xy;
    float e = Edge(p), one = max(fwidth(p.x), 0.0001), alpha = saturate(0.5 - e / one);

    // A shadow that ends soon, because where there is one, a click doesn't reach the window behind.
    // One that hangs would also run along the rest of the top of the screen, so it ends at its sides.
    float beside = lerp(1, smoothstep(20, 13, abs(p.x - (Box.x + Box.z) / 2) - (Box.z - Box.x) / 2), Form.w);
    // Beside it, the bar's own glass goes on: this one gives way to it without a seam, and is as thick as that one there.
    float out_ = abs(p.x - (Box.x + Box.z) / 2) - (Box.z - Box.x) / 2, barred = step(0.5, Pane.z), there = barred * smoothstep(0, 13, out_);
    beside = lerp(beside, smoothstep(0, 14, min(p.x, Pane.x - p.x)) * smoothstep(34, 20, out_), barred);
    float deep = lerp(Form.y, min(30, Pane.z * 0.39), there), thick = lerp(Form.z, min(30, Pane.z * 0.39) * 1.13, there), quick = lerp(Tune.x, 4, there);
    alpha *= beside;
    float under = max(0, Edge(p - float2(0, 6)) + 6) / 22;
    float shade = (0.14 * exp(-2 * under * under) + 0.08 * exp(-max(0, e) / 2.5)) * smoothstep(10, 2, e) * beside * (1 - there) * Fine.z;

    const float h = 0.5;
    float2 n = float2(Edge(p - float2(h, 0)) - Edge(p + float2(h, 0)), Edge(p - float2(0, h)) - Edge(p + float2(0, h)));
    n /= max(length(n), 0.0001); // points into the glass
    float d = max(0, -e), u = 1 - saturate(d / deep), u4 = max(0.0001, 1 - u * u * u * u);

    // The surface rises from the edge and flattens out. Light bends where it is steep, by the law for glass.
    float into = atan(thick / deep * u * u * u / pow(u4, 0.75)), after = asin(sin(into) / 1.5);
    float bend = tan(into - after) * thick * (0.9 + pow(u4, 0.25)) * Fine.x;
    // Usual glass is a quarter frosted. Below that the middle gets sharper, above it everything gets softer.
    float frosted = saturate((Tune.y - 0.25) / 0.75), clear = max(pow(u, quick) * (1 - 0.65 * frosted), 0.7 * saturate(1 - Tune.y * 4));
    float2 r_ = p + n * bend * 0.95, g_ = p + n * bend, b_ = p + n * bend * 1.05;
    float3 soft = lerp(float3(At(Soft, r_).r, At(Soft, g_).g, At(Soft, b_).b), At(Wide, g_), frosted);
    float3 c = lerp(soft, float3(At(Sharp, r_).r, At(Sharp, g_).g, At(Sharp, b_).b), clear);
    const float3 eye = float3(0.3, 0.59, 0.11);
    c = lerp(dot(c, eye), c, 1.3);

    // Smoked a little, and more over something bright, so that white writing stays readable.
    float light = dot(At(Wide, p), eye), smoke = saturate(0.20 + 0.60 * light * sqrt(light) - 0.14 * u * u + Tune.z);
    float3 smoked = c * (1 - smoke) + float3(0.075, 0.08, 0.095) * smoke + float3(0.025, 0.025, 0.03);
    // Milk: brighter than something dark behind it, but never so bright that white writing is lost.
    float milk = saturate(0.34 + 0.40 * light - 0.14 * u * u + Tune.z);
    c = lerp(smoked, c * (1 - milk) + float3(0.40, 0.43, 0.50) * milk, Tune.w);
    c = lerp(c, Tone.rgb * (0.42 + 0.5 * light), Tone.w);

    // The rim: strongest where it faces the light at the upper left and where that leaves again, in the colours around it.
    float facing = dot(n, float2(0.6, 0.8)), hit = pow(abs(facing), 2.2) * (facing > 0 ? 1 : 0.8);
    float thin = exp(-pow(abs(d - 0.65) / 0.62, 2)), glow = exp(-d / 4.5), dark = exp(-pow(abs(d - 3.4) / 2.2, 2));
    float shine = min(1, Fine.y * (thin * (0.20 + 0.72 * hit) + glow * (0.03 + 0.15 * hit)));
    c = lerp(c * (1 - dark * 0.2 * (1 - hit)), 0.72 + 0.28 * min(1, At(Wide, p - n * 15) * 1.4), shine);
    return float4(saturate(c) * alpha, alpha + shade * (1 - alpha));
}
