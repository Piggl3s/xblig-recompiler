// Dead Pixels - electric shock glow. PC rewrite of the Xbox 360 shader (decoded from its Xenos microcode).
// A pixel that is exactly 'shockColor' becomes 'white'; any other pixel gets 10% of shockColor
// for each of its 12 neighbours (SampleOffsets, set by the game) that is shockColor.
sampler TextureSampler : register(s0);

float4 shockColor = float4(0, 1, 1, 1);
float4 white = float4(1, 1, 1, 1);
float2 SampleOffsets[12];

float IsShock(float4 c) { return all(abs(c - shockColor) < 0.5 / 255.0) ? 1 : 0; }

float4 PS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 t = tex2D(TextureSampler, uv);
    float4 sum = 0;
    [unroll] for (int i = 0; i < 12; i++)
        sum += shockColor * 0.1 * IsShock(tex2D(TextureSampler, uv + SampleOffsets[i]));
    return IsShock(t) > 0 ? white : sum;
}

technique Desaturate { pass Pass1 { PixelShader = compile ps_3_0 PS(); } }
