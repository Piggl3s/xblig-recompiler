// Drift - testEffect: a pass-through (decoded from the Xbox microcode: output = texture sample).
sampler TextureSampler : register(s0);
float BloomThreshold;

float4 PixelShaderFunction(float4 color : COLOR0, float2 texCoord : TEXCOORD0) : COLOR0
{
    return tex2D(TextureSampler, texCoord);
}

technique testEffect { pass Pass1 { PixelShader = compile ps_2_0 PixelShaderFunction(); } }
