// Drift - GaussianBlur (XNA Bloom Postprocess sample, 15 taps; offsets and weights set by the game).
sampler TextureSampler : register(s0);
#define SAMPLE_COUNT 15
float2 SampleOffsets[SAMPLE_COUNT];
float SampleWeights[SAMPLE_COUNT];

float4 PixelShaderFunction(float4 color : COLOR0, float2 texCoord : TEXCOORD0) : COLOR0
{
    float4 c = 0;
    for (int i = 0; i < SAMPLE_COUNT; i++)
        c += tex2D(TextureSampler, texCoord + SampleOffsets[i]) * SampleWeights[i];
    return c;
}

technique GaussianBlur { pass Pass1 { PixelShader = compile ps_2_0 PixelShaderFunction(); } }
