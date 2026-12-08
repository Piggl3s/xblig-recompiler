// Dead Pixels - glowing eyes mask. PC rewrite of the Xbox 360 shader (decoded from its Xenos microcode).
// Pixels whose colour is exactly 'eyecolor' become 'White'; everything else becomes 'clear'.
sampler TextureSampler : register(s0);

float4 clear = float4(0, 0, 0, 0);
float4 White = float4(1, 1, 1, 1);
float4 eyecolor = float4(1, 0, 1, 1);

float4 PS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 t = tex2D(TextureSampler, uv);
    return all(abs(t.rgb - eyecolor.rgb) < 0.5 / 255.0) ? White : clear;
}

technique Desaturate { pass Pass1 { PixelShader = compile ps_2_0 PS(); } }
