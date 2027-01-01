// One draw per visible layer. Video is opaque BGRA or NV12, text and images
// already contain premultiplied alpha. The shared screen triangle needs no VB.
cbuffer Layer : register(b0)
{
    float4 rectangle;    // pixel origin and extent
    float4 crop;         // normalized origin and extent
    float4 appearance;   // opacity, type (premultiplied / opaque / NV12), 709, full range
};
Texture2D<float4> layer : register(t0);
Texture2D<float2> chroma : register(t1);
SamplerState linearClamp : register(s0);
float3 PlaneSample(float2 uv)
{
    return float3(layer.SampleLevel(linearClamp, uv, 0).r, chroma.SampleLevel(linearClamp, uv, 0));
}

float4 OverlayColor(float4 position : SV_Position) : SV_Target
{
    float2 local = (position.xy - rectangle.xy) / rectangle.zw;
    float2 uv = crop.xy + local * crop.zw;
    [branch] if (appearance.y == 2)
    {
        // SDR NV12. Interpolate the original planes, then premultiply once.
        uint w, h;
        layer.GetDimensions(w,h);
        float2 footprint = crop.zw / rectangle.zw;
        float3 planes;
        [branch] if (any(footprint * float2(w,h) > 1.5))
        {
            // One draw for downscaled insets. Integrate four bilinear taps
            // across the footprint to limit aliasing in small preview tiles.
            float2 d = footprint * 0.25;
            float2 e = d * float2(1,-1);
            planes = (PlaneSample(uv-d) + PlaneSample(uv+d) +
                      PlaneSample(uv-e) + PlaneSample(uv+e)) * 0.25;
        }
        else planes = PlaneSample(uv);
        float y = planes.x;
        float2 c = planes.yz - 128.0/255.0;
        if (!appearance.w)
        {
            y = (y - 16.0/255.0) * (255.0/219.0);
            c *= 255.0/224.0;
        }
        float3 rgb = appearance.z ?
            y + float3(1.5748*c.y, -0.187324*c.x - 0.468124*c.y, 1.8556*c.x) :
            y + float3(1.4020*c.y, -0.344136*c.x - 0.714136*c.y, 1.7720*c.x);
        return float4(saturate(rgb), 1.0) * appearance.x;
    }
    float4 pixel = layer.SampleLevel(linearClamp, uv, 0);
    pixel.a = max(pixel.a, appearance.y);
    return pixel * appearance.x;
}
