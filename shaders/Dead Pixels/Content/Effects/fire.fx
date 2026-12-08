// Dead Pixels - fire glow mask. PC rewrite of the Xbox 360 shader (decoded from its Xenos microcode).
// Keeps pixels whose colour is exactly one of the six fire colours; everything else becomes 'clear'.
sampler TextureSampler : register(s0);

float4 clear = float4(0, 0, 0, 0);
float4 fire1 = float4(255, 241, 191, 255) / 255.0;
float4 fire2 = float4(255, 237, 135, 255) / 255.0;
float4 fire3 = float4(219, 210,  69, 255) / 255.0;
float4 fire4 = float4(223, 180,   6, 255) / 255.0;
float4 fire5 = float4(224, 113,   6, 255) / 255.0;
float4 fire6 = float4(226,  47,   7, 255) / 255.0;

float Same(float3 a, float4 b) { return all(abs(a - b.rgb) < 0.5 / 255.0) ? 1 : 0; }

float4 PS(float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 t = tex2D(TextureSampler, uv);
    float hit = Same(t.rgb, fire1) + Same(t.rgb, fire2) + Same(t.rgb, fire3)
              + Same(t.rgb, fire4) + Same(t.rgb, fire5) + Same(t.rgb, fire6);
    return hit > 0 ? t : clear;
}

technique Desaturate { pass Pass1 { PixelShader = compile ps_2_0 PS(); } }
