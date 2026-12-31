// One draw per visible layer. Video planes are opaque BGRA, text and images
// already contain premultiplied alpha. The shared screen triangle needs no VB.
cbuffer Layer : register(b0)
{
    float4 rectangle;    // pixel origin and extent
    float4 crop;         // normalized origin and extent
    float4 appearance;   // opacity, force opaque
};
Texture2D<float4> layer : register(t0);
SamplerState linearClamp : register(s0);
float4 OverlayColor(float4 position : SV_Position) : SV_Target
{
    float2 local = (position.xy - rectangle.xy) / rectangle.zw;
    float4 pixel = layer.SampleLevel(linearClamp, crop.xy + local * crop.zw, 0);
    pixel.a = max(pixel.a, appearance.y);
    return pixel * appearance.x;
}
