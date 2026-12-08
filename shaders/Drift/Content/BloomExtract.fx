// Drift - BloomExtract (XNA Bloom Postprocess sample). Verified against the Xbox microcode:
// output = saturate((colour - BloomThreshold) / (1 - BloomThreshold))
sampler TextureSampler : register(s0);
float BloomThreshold;

float4 PixelShaderFunction(float4 color : COLOR0, float2 texCoord : TEXCOORD0) : COLOR0
{
    float4 c = tex2D(TextureSampler, texCoord);
    return saturate((c - BloomThreshold) / (1 - BloomThreshold));
}

technique BloomExtract { pass Pass1 { PixelShader = compile ps_2_0 PixelShaderFunction(); } }
