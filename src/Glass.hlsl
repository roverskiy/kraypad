// Стекло: преломляет фон у кромки, как выпуклая линза, и добавляет блик.
// Сборка: fxc /T ps_3_0 /E main /Fo src\Glass.ps src\Glass.hlsl (fxc входит в Windows SDK).
sampler2D Back : register(s0);
float2 Size : register(c0);      // размер стекла
float Radius : register(c1);     // скругление
float Bezel : register(c2);      // ширина выпуклой кромки
float Strength : register(c3);   // сила преломления
float4 Tint : register(c4);      // оттенок и его плотность
float Rim : register(c5);        // яркость блика

float Dist(float2 p, float2 h, float r)
{
    float2 q = abs(p) - h + r;
    return min(max(q.x, q.y), 0) + length(max(q, 0)) - r;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 h = Size * 0.5, p = (uv - 0.5) * Size;
    float r = min(Radius, min(h.x, h.y));
    float d = Dist(p, h, r);

    // Нормаль к кромке. Внутри берём более круглую форму, чтобы на диагоналях не было излома.
    float rn = min(min(h.x, h.y), r + Bezel);
    float2 n = float2(Dist(p + float2(0.5, 0), h, rn) - Dist(p - float2(0.5, 0), h, rn),
                      Dist(p + float2(0, 0.5), h, rn) - Dist(p - float2(0, 0.5), h, rn));
    n /= max(length(n), 0.0001);

    float t = saturate(1 + d / Bezel);          // 0 внутри, 1 на самой кромке
    float bend = 1 - sqrt(saturate(1 - t * t)); // профиль линзы
    float2 off = -n * bend * Strength / Size;

    // Синий преломляется чуть сильнее красного: тонкая радуга на кромке.
    float4 g = tex2D(Back, saturate(uv + off));
    float4 c = float4(tex2D(Back, saturate(uv + off * 0.88)).r, g.g, tex2D(Back, saturate(uv + off * 1.12)).b, g.a);
    c.rgb = min(c.rgb, c.a);
    c = c * (1 - Tint.a) + float4(Tint.rgb * Tint.a, Tint.a);

    // Свет слева сверху и отражение справа снизу.
    float l = dot(n, float2(-0.55, -0.835));
    float facing = 0.16 + 0.84 * pow(abs(l), 2.5) * (l > 0 ? 1 : 0.6);
    float edge = smoothstep(-1.9, -0.7, d);
    float glow = t * t * t * 0.16;
    float s = Rim * saturate(edge * facing + glow * (0.35 + 0.65 * saturate(l)));
    c.rgb += s * (1 - c.rgb);
    c.a = max(c.a, s);
    return c * saturate(0.5 - d);
}
